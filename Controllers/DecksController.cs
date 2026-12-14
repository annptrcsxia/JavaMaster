using System.Security.Cryptography;
using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/decks")]
public class DecksController : ControllerBase
{
    private static readonly string[] ShareValues = { "public", "private" };

    // No 0/O or 1/I, so a code is easy to read out loud.
    private const string ShareCodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const string DeckUpdatedError = "This deck was updated. Please restart your study session.";

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;

    public DecksController(AppDbContext db, ICurrentUserService me)
    {
        _db = db;
        _me = me;
    }

    // Every field is optional because the deck builder saves partial changes:
    // the older Create Deck page sends Items + Types, the builder sends Cards.
    public record DeckRequest(
        string? Name,
        string? Description,
        int? Cover,
        int? Items,
        string[]? Types,
        string? Share,
        JsonElement? Cards);

    public record DeckCheckRequest(Guid SessionId, int CardIndex, JsonElement Answer);
    public record DeckRevealRequest(Guid SessionId, int CardIndex);
    public record DeckHintRequest(Guid SessionId, int CardIndex, int[]? Exclude);
    public record DeckFinishRequest(Guid SessionId);
    public record ArchiveRequest(bool Archived);

    private record StudyAnswerState(bool? FirstTryCorrect, int Attempts, int HintsUsed = 0);

    // The player's own decks, newest edited first.
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var user = await _me.GetAsync();
        var decks = await _db.Decks
            .AsNoTracking()
            .Where(d => d.OwnerUserId == user.Id)
            .OrderByDescending(d => d.UpdatedAt)
            .ToListAsync();

        return Ok(decks.Select(d => Summary(d, user.Id)));
    }

    // A deck opens for its owner, and for anyone with the link when it is public.
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var user = await _me.GetAsync();
        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck == null) return NotFound(new { error = "Deck not found." });
        if (deck.OwnerUserId != user.Id && (deck.Share != "public" || deck.IsArchived))
            return NotFound(new { error = "Deck not found." });

        return deck.OwnerUserId == user.Id
            ? Ok(Summary(deck, user.Id))
            : Ok(PublicSummary(deck));
    }

    // A shared deck shows its details but not its cards or answer keys.
    [HttpGet("code/{code}")]
    public async Task<IActionResult> FindByCode(string code)
    {
        await _me.GetAsync();
        var clean = (code ?? "").Trim().ToUpperInvariant();
        if (clean.Length != GameRules.DeckShareCodeLength)
            return NotFound(new { error = "No public deck matches that code." });

        var found = await _db.Decks
            .AsNoTracking()
            .Where(d => d.ShareCode == clean && d.Share == "public" && !d.IsArchived)
            .Select(d => new { d.Id })
            .FirstOrDefaultAsync();

        if (found == null) return NotFound(new { error = "No public deck matches that code." });
        return Ok(new { id = found.Id });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] DeckRequest req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        var applied = Apply(req, null);
        if (applied.error != null) return BadRequest(new { error = applied.error });

        var deck = applied.deck!;
        deck.OwnerUserId = user.Id;
        deck.ShareCode = await NewShareCodeAsync();
        deck.CreatedAt = DateTime.UtcNow;
        deck.UpdatedAt = deck.CreatedAt;

        _db.Decks.Add(deck);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return StatusCode(201, Summary(deck, user.Id));
    }

    // Publishes or saves a deck. Only the fields that were sent are replaced.
    [HttpPatch("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] DeckRequest req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var deck = await _db.Decks.FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == user.Id);
        if (deck == null) return NotFound(new { error = "Deck not found." });

        var applied = Apply(req, deck);
        if (applied.error != null) return BadRequest(new { error = applied.error });

        deck.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(Summary(deck, user.Id));
    }

    // Permanent delete: archived decks only. Progress, sessions and history
    // belong to the deck, so they go with it.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var deck = await _db.Decks.FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == user.Id);
        if (deck == null) return NotFound(new { error = "Deck not found." });
        if (!deck.IsArchived) return BadRequest(new { error = "Archive the deck first." });

        _db.DeckStudySessions.RemoveRange(
            await _db.DeckStudySessions.Where(s => s.DeckId == id).ToListAsync());
        _db.UserDeckProgress.RemoveRange(
            await _db.UserDeckProgress.Where(p => p.DeckId == id).ToListAsync());
        _db.Decks.Remove(deck);
        await _db.SaveChangesAsync();

        await tx.CommitAsync();
        return NoContent();
    }

    // Public or Private. This does not move UpdatedAt, because changing who can
    // see a deck is not an edit of its cards.
    [HttpPatch("{id:int}/share")]
    public async Task<IActionResult> SetShare(int id, [FromBody] DeckRequest? req)
    {
        var share = req?.Share ?? "";
        if (!ShareValues.Contains(share))
            return BadRequest(new { error = "Share must be public or private." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var deck = await _db.Decks.FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == user.Id);
        if (deck == null) return NotFound(new { error = "Deck not found." });

        deck.Share = share;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { id = deck.Id, share = deck.Share });
    }

    // Archive / Restore: does not move UpdatedAt, because it is not an edit.
    [HttpPatch("{id:int}/archive")]
    public async Task<IActionResult> SetArchive(int id, [FromBody] ArchiveRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing archive state." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var deck = await _db.Decks.FirstOrDefaultAsync(d => d.Id == id && d.OwnerUserId == user.Id);
        if (deck == null) return NotFound(new { error = "Deck not found." });

        deck.IsArchived = req.Archived;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new { id = deck.Id, isArchived = deck.IsArchived });
    }

    // Starts a study session. The browser gets questions without answer keys.
    [HttpGet("{id:int}/study")]
    public async Task<IActionResult> Study(int id)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var startedAt = DateTime.UtcNow;
        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck == null || (deck.OwnerUserId != user.Id && (deck.Share != "public" || deck.IsArchived)))
            return NotFound(new { error = "Deck not found." });

        var questions = DeckStudy.Questions(deck.Cards);
        if (questions.Count == 0)
            return BadRequest(new { error = "This deck has no playable cards yet." });

        var session = new DeckStudySession { UserId = user.Id, DeckId = deck.Id, StartedAt = startedAt };
        _db.DeckStudySessions.Add(session);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            sessionId = session.Id,
            deck = DeckInfo(deck, user.Id, questions.Count),
            rules = new
            {
                passAccuracy = GameRules.DeckPassAccuracy,
                xpReward = GameRules.DeckCompletionXp,
                coinsReward = GameRules.DeckCompletionCoins,
                refillCost = GameRules.DeckRefillCost,
                maxHintsPerQuestion = GameRules.DeckMaxHintsPerQuestion
            },
            questions
        });
    }

    // One answer. The server checks it and remembers whether the first try was right.
    [HttpPost("{id:int}/check")]
    public async Task<IActionResult> Check(int id, [FromBody] DeckCheckRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing answer." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var session = await FindSessionAsync(id, req.SessionId, user.Id);
        if (session == null || session.CompletedAt != null)
            return BadRequest(new { error = "This study session is not active." });

        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck?.UpdatedAt > session.StartedAt)
            return Conflict(new { error = DeckUpdatedError });
        var card = deck == null ? null : DeckStudy.CardAt(deck.Cards, req.CardIndex);
        if (card == null || DeckStudy.Reveal(card.Value) == null)
            return BadRequest(new { error = "Unknown card." });

        var result = DeckStudy.Check(card.Value, req.Answer);
        var key = req.CardIndex.ToString();
        var answers = ReadAnswers(session.AnswersJson);
        if (answers.TryGetValue(key, out var existing))
            answers[key] = existing with
            {
                FirstTryCorrect = existing.FirstTryCorrect ?? result.Correct,
                Attempts = existing.Attempts + 1
            };
        else
            answers[key] = new StudyAnswerState(result.Correct, 1);

        session.AnswersJson = JsonSerializer.Serialize(answers);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { correct = result.Correct, wrong = result.Wrong });
    }

    // Reveal is an explicit hint, so it marks the card as not correct on the first try.
    [HttpPost("{id:int}/reveal")]
    public async Task<IActionResult> Reveal(int id, [FromBody] DeckRevealRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing card." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var session = await FindSessionAsync(id, req.SessionId, user.Id);
        if (session == null || session.CompletedAt != null)
            return BadRequest(new { error = "This study session is not active." });

        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck?.UpdatedAt > session.StartedAt)
            return Conflict(new { error = DeckUpdatedError });
        var card = deck == null ? null : DeckStudy.CardAt(deck.Cards, req.CardIndex);
        var answer = card == null ? null : DeckStudy.Reveal(card.Value);
        if (answer == null) return BadRequest(new { error = "Unknown card." });

        var key = req.CardIndex.ToString();
        var answers = ReadAnswers(session.AnswersJson);
        var state = answers.GetValueOrDefault(key) ?? new StudyAnswerState(null, 0);
        answers[key] = state with { FirstTryCorrect = state.FirstTryCorrect ?? false };
        session.AnswersJson = JsonSerializer.Serialize(answers);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return Ok(new { answer });
    }

    // A hint only names a wrong option; it never sends the correct answer.
    [HttpPost("{id:int}/hint")]
    public async Task<IActionResult> Hint(int id, [FromBody] DeckHintRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing card." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var session = await FindSessionAsync(id, req.SessionId, user.Id);
        if (session == null || session.CompletedAt != null)
            return BadRequest(new { error = "This study session is not active." });

        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck?.UpdatedAt > session.StartedAt)
            return Conflict(new { error = DeckUpdatedError });
        var card = deck == null ? null : DeckStudy.CardAt(deck.Cards, req.CardIndex);
        if (card == null) return BadRequest(new { error = "Unknown card." });

        var key = req.CardIndex.ToString();
        var answers = ReadAnswers(session.AnswersJson);
        var state = answers.GetValueOrDefault(key) ?? new StudyAnswerState(null, 0);
        if (state.HintsUsed >= GameRules.DeckMaxHintsPerQuestion)
            return BadRequest(new { error = "You have used all your hints for this card." });

        var index = DeckStudy.Hint(card.Value, req.Exclude ?? Array.Empty<int>());
        if (index == null) return Ok(new { index = (int?)null, quantity = (int?)null });

        // The server spends the hint, so calling this endpoint directly cannot
        // bypass the inventory the way a browser-only check could.
        var hintItem = await _db.ShopItems.FirstOrDefaultAsync(s => s.Code == "HINT" && s.IsActive);
        if (hintItem == null)
            return BadRequest(new { error = "Hints are not available right now." });

        var inventory = await _db.UserInventory.FindAsync(user.Id, hintItem.Id);
        var owned = inventory?.Quantity ?? 0;
        if (owned < 1)
            return BadRequest(new { error = "You have no hints left.", owned });

        inventory!.Quantity = owned - 1;
        answers[key] = state with { HintsUsed = state.HintsUsed + 1 };
        session.AnswersJson = JsonSerializer.Serialize(answers);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new { index, quantity = inventory.Quantity });
    }

    // Finishing a deck pays XP and coins once. The score comes from the
    // server-side first-try results, never from a number sent by the browser.
    [HttpPost("{id:int}/complete")]
    public async Task<IActionResult> Complete(int id, [FromBody] DeckFinishRequest? req)
    {
        if (req == null || req.SessionId == Guid.Empty)
            return BadRequest(new { error = "Missing study session." });

        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        var session = await FindSessionAsync(id, req.SessionId, user.Id);
        if (session == null) return NotFound(new { error = "Study session not found." });
        if (session.CompletedAt != null)
            return BadRequest(new { error = "This study session is already finished." });

        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck == null) return NotFound(new { error = "Deck not found." });
        if (deck.UpdatedAt > session.StartedAt)
            return Conflict(new { error = DeckUpdatedError });

        var questionIndexes = DeckStudy.QuestionIndexes(deck.Cards);
        var total = questionIndexes.Count;
        var answers = ReadAnswers(session.AnswersJson);
        var correct = questionIndexes.Count(index =>
            answers.GetValueOrDefault(index.ToString())?.FirstTryCorrect == true);
        var accuracy = total == 0 ? 0 : (int)Math.Round(correct * 100.0 / total);

        if (accuracy < GameRules.DeckPassAccuracy)
        {
            // Leave the session open so the same attempt can be retried.
            return BadRequest(new
            {
                error = $"You need at least {GameRules.DeckPassAccuracy}% accuracy to pass.",
                accuracy
            });
        }

        var progress = await _db.UserDeckProgress.FindAsync(user.Id, deck.Id);
        var firstTime = progress == null;
        var now = DateTime.UtcNow;

        var tier = DeckRewardRules.For(accuracy);
        var tooSmall = total < GameRules.DeckMinCardsForReward;
        var typeCount = ReadQuestionTypes(deck.QuestionTypes)
            .Distinct(StringComparer.Ordinal).Count();
        var tooSimple = !tooSmall && typeCount < GameRules.DeckMinTypesForReward;
        var ineligible = tooSmall || tooSimple;
        var dueXp = ineligible ? 0 : tier.Xp;
        var dueCoins = ineligible ? 0 : tier.Coins;
        var paidXp = progress?.PaidXp ?? 0;
        var paidCoins = progress?.PaidCoins ?? 0;
        var xp = Math.Max(0, dueXp - paidXp);
        var coins = Math.Max(0, dueCoins - paidCoins);

        var ranks = await _db.Ranks.ToListAsync();
        var rankBefore = RankCalculator.For(user.TotalXp, ranks);
        var xpBefore = user.TotalXp;

        user.TotalXp += xp;
        if (xp > 0) user.XpUpdatedAt = now;
        user.Coins += coins;

        if (progress == null)
        {
            progress = new UserDeckProgress { UserId = user.Id, DeckId = deck.Id };
            _db.UserDeckProgress.Add(progress);
        }
        progress.TimesCompleted++;
        if (accuracy > progress.BestAccuracy)
        {
            progress.BestAccuracy = accuracy;
            progress.BestAchievedAt = now;
        }
        else if (progress.BestAchievedAt == null)
        {
            // Rows that predate the reward columns still get a stable tie time.
            progress.BestAchievedAt = now;
        }
        progress.LastPlayedAt = now;
        progress.PaidXp += xp;
        progress.PaidCoins += coins;
        session.CompletedAt = now;

        var reason = tooSmall ? "too-small"
                   : tooSimple ? "too-simple"
                   : (xp == 0 && coins == 0)
                       ? (progress.PaidXp >= GameRules.DeckCompletionXp
                          && progress.PaidCoins >= GameRules.DeckCompletionCoins
                              ? "already-full"
                              : "no-change")
                   : firstTime ? "first-clear" : "top-up";

        var rankAfter = RankCalculator.For(user.TotalXp, ranks);
        if (firstTime && xp > 0)
            NotificationService.Add(
                _db, user.Id,
                $"You finished {deck.Name}. +{xp} XP, +{coins} coins.",
                "🎉", "deck");
        else if (!firstTime && xp > 0)
            NotificationService.Add(
                _db, user.Id,
                $"Deck reward improved for {deck.Name}. +{xp} XP, +{coins} coins.",
                "⭐", "deck");
        if (rankAfter.Name != rankBefore.Name)
            NotificationService.Add(
                _db, user.Id,
                $"You reached the {rankAfter.Name} rank!",
                "⭐", "rank");

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            xpBefore,
            xpAfter = user.TotalXp,
            xpEarned = xp,
            rankBefore = rankBefore.Name,
            rankAfter = rankAfter.Name,
            rankIcon = "/rank titles/" + rankAfter.IconFile,
            rankMinXp = rankAfter.RankMinXp,
            rankMaxXp = rankAfter.RankMaxXp,
            coinsEarned = coins,
            coinsTotal = user.Coins,
            firstTime,
            accuracy,
            percentEarned = tier.Percent,
            reason,
            tooSmall,
            tooSimple,
            typeCount,
            minCardsForReward = GameRules.DeckMinCardsForReward,
            minTypesForReward = GameRules.DeckMinTypesForReward,
            fullXp = GameRules.DeckCompletionXp,
            fullCoins = GameRules.DeckCompletionCoins,
            paidXp = progress.PaidXp,
            paidCoins = progress.PaidCoins,
            bestAccuracy = progress.BestAccuracy
        });
    }

    // Leaderboard: one row per player, using their best passed run. Failed runs
    // (at or below 40%) are left out. A tie goes to the player who first reached
    // that accuracy. Your own row is returned even outside the top ten.
    [HttpGet("{id:int}/leaderboard")]
    public async Task<IActionResult> Leaderboard(int id)
    {
        var user = await _me.GetAsync();
        var deck = await _db.Decks.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (deck == null || (deck.OwnerUserId != user.Id && (deck.Share != "public" || deck.IsArchived)))
            return NotFound(new { error = "Deck not found." });

        var ranks = await _db.Ranks.AsNoTracking().ToListAsync();

        var rows = await _db.UserDeckProgress
            .Where(p => p.DeckId == id && p.BestAccuracy > GameRules.DeckFailAccuracy)
            .Join(_db.Users.Where(u => !u.IsDeleted), p => p.UserId, u => u.Id,
                  (p, u) => new
                  {
                      p.UserId,
                      u.FullName,
                      u.AvatarPath,
                      u.TotalXp,
                      p.BestAccuracy,
                      p.BestAchievedAt,
                      p.LastPlayedAt
                  })
            .ToListAsync();

        // Highest accuracy first; the earlier achievement wins a tie. The order
        // is decided here, not in SQL, so the rank number and "isYou" stay in sync.
        var board = rows
            .OrderByDescending(r => r.BestAccuracy)
            .ThenBy(r => r.BestAchievedAt ?? r.LastPlayedAt)
            .Select((r, i) =>
            {
                var rank = RankCalculator.For(r.TotalXp, ranks);
                return new
                {
                    rank = i + 1,
                    name = r.FullName,
                    avatar = r.AvatarPath ?? MeController.DefaultAvatar,
                    rankName = rank.Name,
                    rankIcon = "/rank titles/" + rank.IconFile,
                    accuracy = r.BestAccuracy,
                    isYou = r.UserId == user.Id
                };
            })
            .ToList();

        return Ok(new
        {
            entries = board.Take(10),
            you = board.FirstOrDefault(b => b.isYou),
            players = board.Count
        });
    }

    private Task<DeckStudySession?> FindSessionAsync(int deckId, Guid sessionId, int userId) =>
        _db.DeckStudySessions.FirstOrDefaultAsync(s =>
            s.Id == sessionId && s.UserId == userId && s.DeckId == deckId);

    private static Dictionary<string, StudyAnswerState> ReadAnswers(string json)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, StudyAnswerState>>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private static string[] ReadQuestionTypes(string json)
    {
        try { return JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>(); }
        catch (JsonException) { return Array.Empty<string>(); }
    }

    private static object DeckInfo(Deck deck, int userId, int items)
    {
        var types = ReadQuestionTypes(deck.QuestionTypes);

        return new
        {
            id = deck.Id,
            name = deck.Name,
            cover = deck.CoverNumber,
            items,
            share = deck.Share,
            shareCode = deck.ShareCode,
            isOwner = deck.OwnerUserId == userId,
            types
        };
    }

    private record Applied(Deck? deck, string? error);

    // Validates the request and applies it to a new deck (create) or a stored deck (update).
    private static Applied Apply(DeckRequest req, Deck? target)
    {
        var deck = target ?? new Deck();
        var isCreate = target == null;

        if (isCreate || req.Name != null)
        {
            var name = req.Name?.Trim() ?? "";
            if (name.Length == 0)
                return new(null, "Enter a deck name.");
            // Keep an older deck's existing (longer) name editable; only a new
            // or changed name has to fit the current limit.
            if (name.Length > GameRules.DeckNameMaxLength && (isCreate || name != deck.Name))
                return new(null, $"Deck name can be at most {GameRules.DeckNameMaxLength} characters.");
            deck.Name = name;
        }

        if (req.Description != null)
        {
            var description = req.Description.Trim();
            if (description.Length > GameRules.DeckDescriptionMaxLength)
                return new(null, $"Description can be at most {GameRules.DeckDescriptionMaxLength} characters.");
            deck.Description = description.Length == 0 ? null : description;
        }

        if (isCreate || req.Cover != null)
        {
            if (req.Cover == null || req.Cover < 1 || req.Cover > GameRules.DeckCoverCount)
                return new(null, "Choose a cover image.");
            deck.CoverNumber = req.Cover.Value;
        }

        if (req.Share != null)
        {
            if (!ShareValues.Contains(req.Share))
                return new(null, "Choose who can see this deck.");
            deck.Share = req.Share;
        }

        if (req.Cards != null)
        {
            // The builder saves the card list as JSON. Every card is checked and
            // rebuilt here, so the API cannot be used to store an arbitrary blob
            // or a card the Study Deck page cannot grade.
            if (!TryBuildCards(req.Cards.Value, out var cardsJson, out var count,
                               out var types, out var cardError))
                return new(null, cardError);

            deck.Cards = cardsJson;
            deck.ItemCount = count;
            deck.QuestionTypes = JsonSerializer.Serialize(types);
        }
        else if (isCreate)
        {
            // The older Create Deck page sends a target item count and a type list
            // instead of cards. It still works, so that page is not broken.
            if (req.Items == null || !GameRules.DeckItemOptions.Contains(req.Items.Value))
                return new(null, "Select the number of items.");

            var chosen = req.Types ?? Array.Empty<string>();
            if (chosen.Length == 0 || chosen.Any(t => !GameRules.DeckQuestionTypes.Contains(t)))
                return new(null, "Keep at least one question type.");

            deck.ItemCount = req.Items.Value;
            deck.QuestionTypes = JsonSerializer.Serialize(
                GameRules.DeckQuestionTypes.Where(chosen.Contains));
        }

        return new(deck, null);
    }

    // Validates and rebuilds the card list. The browser-sent JSON is never
    // stored verbatim: only the fields the Study Deck page understands survive.
    private static bool TryBuildCards(
        JsonElement cards,
        out string json,
        out int count,
        out string[] types,
        out string? error)
    {
        json = "[]";
        count = 0;
        types = Array.Empty<string>();
        error = null;

        if (cards.ValueKind != JsonValueKind.Array)
        {
            error = "The cards must be a list.";
            return false;
        }

        count = cards.GetArrayLength();
        if (count < GameRules.DeckMinCards)
        {
            error = "Add at least one card.";
            return false;
        }
        if (count > GameRules.DeckCardMaxCount)
        {
            error = $"A deck can have at most {GameRules.DeckCardMaxCount} cards.";
            return false;
        }

        var list = new List<Dictionary<string, object?>>();
        var seenTypes = new List<string>();
        var index = 0;

        foreach (var element in cards.EnumerateArray())
        {
            var built = BuildCard(element, index);
            if (built.error != null)
            {
                error = built.error;
                return false;
            }

            list.Add(built.card!);
            if (!seenTypes.Contains(built.type)) seenTypes.Add(built.type);
            index++;
        }

        json = JsonSerializer.Serialize(list);
        if (json.Length > GameRules.DeckCardsMaxJsonLength)
        {
            error = "This deck is too large to save.";
            return false;
        }

        types = GameRules.DeckQuestionTypes.Where(seenTypes.Contains).ToArray();
        return true;
    }

    internal static (Dictionary<string, object?>? card, string type, string? error) BuildCard(
        JsonElement element, int index)
    {
        var label = $"Card {index + 1}: ";
        if (element.ValueKind != JsonValueKind.Object)
            return (null, "", label + "invalid card.");

        var type = Str(element, "type");
        if (!GameRules.DeckQuestionTypes.Contains(type))
            return (null, type, label + "unknown question type.");

        var question = Str(element, "question").Trim();
        if (question.Length == 0)
            return (null, type, label + "enter a question.");
        if (question.Length > GameRules.DeckQuestionMaxLength)
            return (null, type, label + $"question can be at most {GameRules.DeckQuestionMaxLength} characters.");

        var card = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["question"] = question
        };

        // The deck builder uses numeric ids to identify cards while editing.
        if (element.TryGetProperty("id", out var id))
        {
            if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number))
                card["id"] = number;
            else if (id.ValueKind == JsonValueKind.String)
                card["id"] = id.GetString();
        }

        string? error;
        switch (type)
        {
            case "multiple-choice": error = ReadChoice(element, label, card); break;
            case "true-false":      error = ReadTrueFalse(element, label, card); break;
            case "matching":        error = ReadMatching(element, label, card); break;
            case "fill-blank-code": error = ReadCode(element, label, false, card); break;
            case "drag-drop-code":  error = ReadCode(element, label, true, card); break;
            default:                error = label + "unknown question type."; break;
        }

        return error == null ? (card, type, null) : (null, type, error);
    }

    private static string? ReadChoice(JsonElement element, string label, Dictionary<string, object?> data)
    {
        var options = Arr(element, "options").Select(Trimmed).ToList();
        if (options.Count != 4 || options.Any(o => o.Length == 0))
            return label + "enter all 4 options.";
        if (options.Any(o => o.Length > GameRules.DeckOptionMaxLength))
            return label + $"each option can be at most {GameRules.DeckOptionMaxLength} characters.";
        if (options.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4)
            return label + "options must all be different.";

        if (!element.TryGetProperty("correct", out var correctElement)
            || correctElement.ValueKind != JsonValueKind.Number
            || !correctElement.TryGetInt32(out var correct)
            || correct < 0 || correct > 3)
            return label + "choose the correct option.";

        data["options"] = options;
        data["correct"] = correct;
        return null;
    }

    private static string? ReadTrueFalse(JsonElement element, string label, Dictionary<string, object?> data)
    {
        if (!element.TryGetProperty("answer", out var answer)
            || (answer.ValueKind != JsonValueKind.True && answer.ValueKind != JsonValueKind.False))
            return label + "choose True or False.";

        data["answer"] = answer.GetBoolean();
        return null;
    }

    private static string? ReadMatching(JsonElement element, string label, Dictionary<string, object?> data)
    {
        var raw = Arr(element, "pairs");
        if (raw.Length < GameRules.DeckMinPairs || raw.Length > GameRules.DeckMaxPairs)
            return label + $"use {GameRules.DeckMinPairs} to {GameRules.DeckMaxPairs} pairs.";

        var pairs = new List<Dictionary<string, string>>();
        foreach (var pair in raw)
        {
            var item = Str(pair, "item").Trim();
            var answer = Str(pair, "answer").Trim();
            if (item.Length == 0 || answer.Length == 0)
                return label + "fill in every pair.";
            if (item.Length > GameRules.DeckMatchTextMaxLength
                || answer.Length > GameRules.DeckMatchTextMaxLength)
                return label + $"pair text can be at most {GameRules.DeckMatchTextMaxLength} characters.";

            pairs.Add(new Dictionary<string, string> { ["item"] = item, ["answer"] = answer });
        }

        if (pairs.Select(p => p["item"]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != pairs.Count)
            return label + "items must all be different.";
        if (pairs.Select(p => p["answer"]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != pairs.Count)
            return label + "answers must all be different.";

        data["pairs"] = pairs;
        return null;
    }

    private static string? ReadCode(
        JsonElement element, string label, bool withDecoys, Dictionary<string, object?> data)
    {
        var answers = Arr(element, "answers").Select(Trimmed).ToList();
        if (answers.Count < GameRules.DeckMinBlanks || answers.Count > GameRules.DeckMaxBlanks)
            return label + $"use {GameRules.DeckMinBlanks} to {GameRules.DeckMaxBlanks} blanks.";
        if (answers.Any(a => a.Length == 0))
            return label + "fill in every blank answer.";
        if (answers.Any(a => a.Length > GameRules.DeckAnswerMaxLength))
            return label + $"each answer can be at most {GameRules.DeckAnswerMaxLength} characters.";

        var parts = new List<Dictionary<string, object?>>();
        var usedBlanks = new List<int>();
        var codeLength = 0;

        foreach (var part in Arr(element, "parts"))
        {
            if (part.ValueKind != JsonValueKind.Object)
                return label + "invalid code.";

            if (part.TryGetProperty("blank", out var blank))
            {
                if (blank.ValueKind != JsonValueKind.Number || !blank.TryGetInt32(out var index))
                    return label + "invalid blank.";
                usedBlanks.Add(index);
                parts.Add(new Dictionary<string, object?> { ["blank"] = index });
            }
            else
            {
                var text = Str(part, "text");
                codeLength += text.Length;
                parts.Add(new Dictionary<string, object?> { ["text"] = text });
            }
        }

        if (usedBlanks.Count != answers.Count
            || !usedBlanks.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, answers.Count)))
            return label + "each blank needs exactly one answer.";
        if (codeLength > GameRules.DeckCodeMaxLength)
            return label + $"code can be at most {GameRules.DeckCodeMaxLength} characters.";

        data["parts"] = parts;
        data["answers"] = answers;

        if (!withDecoys) return null;

        var decoys = Arr(element, "decoys").Select(Trimmed).Where(d => d.Length > 0).ToList();
        if (decoys.Count > GameRules.DeckMaxDecoys)
            return label + $"use at most {GameRules.DeckMaxDecoys} decoys.";
        if (decoys.Any(d => d.Length > GameRules.DeckAnswerMaxLength))
            return label + $"each decoy can be at most {GameRules.DeckAnswerMaxLength} characters.";
        if (decoys.Distinct(StringComparer.Ordinal).Count() != decoys.Count)
            return label + "decoys must all be different.";
        if (decoys.Any(d => answers.Contains(d, StringComparer.Ordinal)))
            return label + "a decoy cannot equal an answer.";

        data["decoys"] = decoys;
        return null;
    }

    private static string Str(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static JsonElement[] Arr(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToArray()
            : Array.Empty<JsonElement>();

    private static string Trimmed(JsonElement element) =>
        element.ValueKind == JsonValueKind.String ? (element.GetString() ?? "").Trim() : "";

    private static object Summary(Deck deck, int userId)
    {
        JsonElement cards;
        string[] types;
        try { cards = JsonSerializer.Deserialize<JsonElement>(deck.Cards); }
        catch (JsonException) { cards = JsonSerializer.Deserialize<JsonElement>("[]"); }
        try { types = JsonSerializer.Deserialize<string[]>(deck.QuestionTypes) ?? Array.Empty<string>(); }
        catch (JsonException) { types = Array.Empty<string>(); }

        // Epoch milliseconds keep the browser-side sorting simple (newest edited first).
        static long Ms(DateTime t) =>
            new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        return new
        {
            id = deck.Id,
            name = deck.Name,
            description = deck.Description,
            cover = deck.CoverNumber,
            items = deck.ItemCount,
            share = deck.Share,
            shareCode = deck.ShareCode,
            isArchived = deck.IsArchived,
            isOwner = deck.OwnerUserId == userId,
            types,
            cards,
            createdAt = Ms(deck.CreatedAt),
            updatedAt = Ms(deck.UpdatedAt)
        };
    }

    // A public deck that belongs to someone else: metadata only, no cards.
    private static object PublicSummary(Deck deck)
    {
        string[] types;
        try { types = JsonSerializer.Deserialize<string[]>(deck.QuestionTypes) ?? Array.Empty<string>(); }
        catch (JsonException) { types = Array.Empty<string>(); }

        static long Ms(DateTime t) =>
            new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        return new
        {
            id = deck.Id,
            name = deck.Name,
            description = deck.Description,
            cover = deck.CoverNumber,
            items = deck.ItemCount,
            share = deck.Share,
            shareCode = deck.ShareCode,
            isArchived = deck.IsArchived,
            isOwner = false,
            types,
            cards = Array.Empty<object>(),
            createdAt = Ms(deck.CreatedAt),
            updatedAt = Ms(deck.UpdatedAt)
        };
    }

    // A new random code that is not already used by another deck.
    private async Task<string> NewShareCodeAsync()
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            var code = new string(Enumerable.Range(0, GameRules.DeckShareCodeLength)
                .Select(_ => ShareCodeChars[RandomNumberGenerator.GetInt32(ShareCodeChars.Length)])
                .ToArray());
            if (!await _db.Decks.AnyAsync(d => d.ShareCode == code)) return code;
        }
        throw new InvalidOperationException("Could not create a unique deck code.");
    }
}
