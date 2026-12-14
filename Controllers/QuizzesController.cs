using System.Security.Cryptography;
using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

// Teacher-side quiz builder. A quiz is the reusable content; the live room
// itself is not part of this controller yet.
[ApiController]
[Route("api/quizzes")]
public class QuizzesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;

    public QuizzesController(AppDbContext db, ICurrentUserService me)
    {
        _db = db;
        _me = me;
    }

    public record QuizRequest(string? Name, string? Share, int Cover, JsonElement[]? Cards);
    public record ScheduleRequest(DateTime ScheduledAt);
    public record StatusRequest(string? Status);
    public record ArchiveRequest(bool Archived);
    public record QuestionRequest(int Index);

    // Students may read nothing here, and may not change a quiz. The static
    // teacher pages are still reachable, but every API call is checked.
    private static bool IsTeacher(User user) =>
        user.Role is UserRole.Professor or UserRole.Admin;

    private static IActionResult Forbidden() =>
        new ObjectResult(new { error = "Teacher access only." }) { StatusCode = 403 };

    // ---------- Endpoints ----------

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var rows = await _db.Quizzes
            .Where(q => q.OwnerUserId == user.Id)
            .OrderByDescending(q => q.UpdatedAt)
            .Select(q => new
            {
                q.Id, q.Name, q.Share, q.CoverNumber, q.Status, q.Code,
                q.ScheduledAt, q.FinishedAt, q.IsArchived, q.CreatedAt, q.UpdatedAt,
                ItemTypes = q.Items.Select(i => i.Type).ToList()
            })
            .ToListAsync();

        return Ok(rows.Select(r => new
        {
            id = r.Id,
            name = r.Name,
            share = r.Share,
            cover = r.CoverNumber,
            status = r.Status,
            code = r.Code,
            scheduledAt = UtcN(r.ScheduledAt),
            finishedAt = UtcN(r.FinishedAt),
            isArchived = r.IsArchived,
            items = r.ItemTypes.Count,
            types = OrderTypes(r.ItemTypes),
            createdAt = Utc(r.CreatedAt),
            updatedAt = Utc(r.UpdatedAt)
        }));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.Include(q => q.Items)
            .FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });

        return Ok(ToDetail(quiz, quiz.Items));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] QuizRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var v = Validate(req);
        if (v.error != null) return BadRequest(new { error = v.error });

        var now = DateTime.UtcNow;
        var quiz = new Quiz
        {
            OwnerUserId = user.Id,
            Name = v.name,
            Share = v.share,
            CoverNumber = req.Cover,
            Status = "dr",
            CreatedAt = now,
            UpdatedAt = now,
            Items = v.items
        };

        if (!await AddWithNewCodeAsync(quiz))
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { error = "Could not create the quiz right now. Try again." });

        return StatusCode(201, ToDetail(quiz, v.items));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] QuizRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.Include(q => q.Items)
            .FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });
        if (quiz.Status == "live") return BadRequest(new { error = "This quiz is live. End it first." });

        var v = Validate(req);
        if (v.error != null) return BadRequest(new { error = v.error });

        await using var tx = await _db.Database.BeginTransactionAsync();

        // Delete the old items first, so the unique (QuizId, Position) index
        // never clashes while the replacement rows are inserted.
        _db.QuizItems.RemoveRange(quiz.Items);
        await _db.SaveChangesAsync();

        foreach (var item in v.items)
        {
            item.QuizId = quiz.Id;
            _db.QuizItems.Add(item);
        }
        quiz.Name = v.name;
        quiz.Share = v.share;
        quiz.CoverNumber = req.Cover;
        quiz.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        await tx.CommitAsync();

        return Ok(ToDetail(quiz, v.items));
    }

    [HttpPost("{id:int}/schedule")]
    public async Task<IActionResult> Schedule(int id, [FromBody] ScheduleRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });
        if (quiz.Status is "live" or "fin")
            return BadRequest(new { error = "This quiz already started." });

        var when = req.ScheduledAt.ToUniversalTime();
        if (when < DateTime.UtcNow.AddMinutes(-1))
            return BadRequest(new { error = "Pick a time that has not passed." });

        quiz.ScheduledAt = when;
        quiz.Status = "sch";
        await _db.SaveChangesAsync();

        return Ok(new { id = quiz.Id, status = quiz.Status, scheduledAt = UtcN(quiz.ScheduledAt) });
    }

    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> SetStatus(int id, [FromBody] StatusRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var status = req.Status ?? "";
        if (status is not ("live" or "fin"))
            return BadRequest(new { error = "Status must be live or fin." });

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });

        if (quiz.Status != status)
        {
            if (quiz.Status == "fin") return BadRequest(new { error = "This quiz is already finished." });
            quiz.Status = status;
            if (status == "fin") quiz.FinishedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        return Ok(new { id = quiz.Id, status = quiz.Status, finishedAt = UtcN(quiz.FinishedAt) });
    }

    [HttpPatch("{id:int}/archive")]
    public async Task<IActionResult> SetArchive(int id, [FromBody] ArchiveRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });

        quiz.IsArchived = req.Archived;
        await _db.SaveChangesAsync();

        return Ok(new { id = quiz.Id, isArchived = quiz.IsArchived });
    }

    // ---------- Live room ----------

    // Teacher starts one item. Resets the timer and hides the answer.
    [HttpPost("{id:int}/question")]
    public async Task<IActionResult> StartQuestion(int id, [FromBody] QuestionRequest req)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.Include(q => q.Items)
            .FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });
        if (quiz.Status == "fin") return BadRequest(new { error = "This quiz is already finished." });

        var item = quiz.Items.FirstOrDefault(i => i.Position == req.Index);
        if (item == null || !QuizLive.IsLive(item.Type))
            return BadRequest(new { error = "This item cannot be played live." });

        quiz.Status = "live";
        quiz.CurrentIndex = req.Index;
        quiz.QuestionStartedAt = DateTime.UtcNow;
        quiz.Revealed = false;
        await _db.SaveChangesAsync();

        return Ok(new { index = quiz.CurrentIndex });
    }

    [HttpPost("{id:int}/reveal")]
    public async Task<IActionResult> Reveal(int id)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });

        quiz.Revealed = true;
        await _db.SaveChangesAsync();

        return Ok(new { revealed = true });
    }

    // Teacher monitor polls this every second.
    [HttpGet("{id:int}/live")]
    public async Task<IActionResult> Live(int id)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (quiz == null) return NotFound(new { error = "Quiz not found." });

        var players = await _db.QuizPlayers.Where(p => p.QuizId == id).ToListAsync();

        var counts = new List<int>();
        var answered = 0;
        if (quiz.CurrentIndex >= 0)
        {
            var item = await _db.QuizItems
                .FirstOrDefaultAsync(i => i.QuizId == id && i.Position == quiz.CurrentIndex);
            if (item != null && QuizLive.IsLive(item.Type))
            {
                var rows = await _db.QuizAnswers
                    .Where(a => a.QuizId == id && a.ItemPosition == quiz.CurrentIndex)
                    .Select(a => new { a.Choice, a.IsCorrect })
                    .ToListAsync();
                answered = rows.Count;
                if (QuizLive.IsChoice(item.Type))
                {
                    var options = QuizLive.Read(item).Options;
                    counts = options.Select((_, n) => rows.Count(r => r.Choice == n)).ToList();
                }
                else
                {
                    // [correct, incorrect]
                    counts = new List<int> { rows.Count(r => r.IsCorrect), rows.Count(r => !r.IsCorrect) };
                }
            }
        }

        var board = players
            .OrderByDescending(p => p.Score).ThenBy(p => p.JoinedAt)
            .Take(5)
            .Select(p => new { name = p.Name, score = p.Score })
            .ToList();

        return Ok(new
        {
            index = quiz.CurrentIndex,
            revealed = quiz.Revealed,
            players = players.Count,
            answered,
            counts,
            board
        });
    }

    [HttpGet("{id:int}/players")]
    public async Task<IActionResult> Players(int id)
    {
        var user = await _me.GetAsync();
        if (!IsTeacher(user)) return Forbidden();

        var owns = await _db.Quizzes.AnyAsync(q => q.Id == id && q.OwnerUserId == user.Id);
        if (!owns) return NotFound(new { error = "Quiz not found." });

        var rows = await _db.QuizPlayers
            .Where(p => p.QuizId == id)
            .OrderBy(p => p.JoinedAt)
            .Select(p => new { id = p.Id, name = p.Name })
            .ToListAsync();

        return Ok(rows);
    }

    // ---------- Output ----------

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? UtcN(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);
    private static string Fix(string msg) => msg.Replace("Card ", "Item ");

    private static string[] OrderTypes(IEnumerable<string> types)
    {
        var set = types.ToHashSet();
        return GameRules.DeckQuestionTypes.Where(set.Contains).ToArray();
    }

    private static object ToDetail(Quiz q, IEnumerable<QuizItem> items)
    {
        var list = items.OrderBy(i => i.Position).ToList();
        return new
        {
            id = q.Id,
            name = q.Name,
            share = q.Share,
            cover = q.CoverNumber,
            status = q.Status,
            code = q.Code,
            scheduledAt = UtcN(q.ScheduledAt),
            finishedAt = UtcN(q.FinishedAt),
            isArchived = q.IsArchived,
            items = list.Count,
            types = OrderTypes(list.Select(i => i.Type)),
            cards = list.Select(ToCard).ToList(),
            createdAt = Utc(q.CreatedAt),
            updatedAt = Utc(q.UpdatedAt)
        };
    }

    private static Dictionary<string, object> ToCard(QuizItem i)
    {
        var card = new Dictionary<string, object>
        {
            ["type"] = i.Type,
            ["question"] = i.Question,
            ["timer"] = i.TimerSeconds
        };
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(i.Data) ?? new();
        foreach (var kv in data) card[kv.Key] = kv.Value;
        return card;
    }

    // ---------- Code ----------

    private const int QuizCodeAttempts = 5;

    private async Task<bool> AddWithNewCodeAsync(Quiz quiz)
    {
        for (var attempt = 0; attempt < QuizCodeAttempts; attempt++)
        {
            var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            if (await _db.Quizzes.AnyAsync(q => q.Code == code))
                continue;

            quiz.Code = code;
            _db.Quizzes.Add(quiz);

            try
            {
                await _db.SaveChangesAsync();
                return true;
            }
            catch (DbUpdateException ex) when (IsDuplicateCode(ex))
            {
                // Another request inserted the same code after the check.
                foreach (var item in quiz.Items)
                    _db.Entry(item).State = EntityState.Detached;
                _db.Entry(quiz).State = EntityState.Detached;
            }
        }

        return false;
    }

    private static bool IsDuplicateCode(DbUpdateException ex) =>
        ex.GetBaseException() is SqlException sql
        && sql.Number is 2601 or 2627
        && sql.Message.Contains("IX_Quizzes_Code", StringComparison.Ordinal);

    // ---------- Validation ----------

    private static (string name, string share, List<QuizItem> items, string? error) Validate(QuizRequest req)
    {
        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0)
            return ("", "", new(), "Enter a quiz name.");
        if (name.Length > GameRules.DeckNameMaxLength)
            return ("", "", new(), $"Quiz name can be at most {GameRules.DeckNameMaxLength} characters.");

        if (req.Cover < 1 || req.Cover > GameRules.DeckCoverCount)
            return ("", "", new(), "Choose a cover image.");

        var share = req.Share ?? "";
        if (!GameRules.DeckShareValues.Contains(share))
            return ("", "", new(), "Share must be public or private.");

        var raw = req.Cards ?? Array.Empty<JsonElement>();
        if (raw.Length < 1)
            return ("", "", new(), "Add at least 1 item.");
        if (raw.Length > GameRules.QuizMaxItems)
            return ("", "", new(), $"A quiz can have at most {GameRules.QuizMaxItems} items.");

        var items = new List<QuizItem>();
        for (var i = 0; i < raw.Length; i++)
        {
            var built = DecksController.BuildCard(raw[i], i);
            if (built.error != null)
                return ("", "", new(), Fix(built.error));

            var card = built.card!;
            var question = card.TryGetValue("question", out var q) ? q?.ToString() ?? "" : "";

            var timerError = ReadTimer(raw[i], i, out var timer);
            if (timerError != null) return ("", "", new(), timerError);

            items.Add(new QuizItem
            {
                Position = i,
                Type = built.type,
                Question = question,
                Data = JsonSerializer.Serialize(card),
                TimerSeconds = timer
            });
        }

        return (name, share, items, null);
    }

    private static string? ReadTimer(JsonElement el, int index, out int seconds)
    {
        seconds = GameRules.QuizDefaultTimer;
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty("timer", out var t)) return null;

        if (t.ValueKind != JsonValueKind.Number || !t.TryGetInt32(out var value)
            || !GameRules.QuizTimers.Contains(value))
            return $"Item {index + 1}: choose a valid timer.";

        seconds = value;
        return null;
    }
}
