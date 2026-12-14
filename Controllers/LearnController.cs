using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/learn")]
public class LearnController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;
    private readonly JavaRunnerService _runner;
    private readonly FriendlyErrorService _friendly;
    private readonly CodeSubmissionLimiter _codeLimiter;
    private readonly IConfiguration _config;

    public LearnController(
        AppDbContext db,
        ICurrentUserService me,
        JavaRunnerService runner,
        FriendlyErrorService friendly,
        CodeSubmissionLimiter codeLimiter,
        IConfiguration config)
    {
        _db = db;
        _me = me;
        _runner = runner;
        _friendly = friendly;
        _codeLimiter = codeLimiter;
        _config = config;
    }

    public record AnswerRequest(int NodeId, JsonElement Answer);

    // The ids of every node that has at least one active question. A node with no
    // questions is a placeholder: it cannot be played and it must not block the
    // node behind it.
    private async Task<HashSet<int>> PlayableNodeIdsAsync() =>
        (await _db.NodeQuestions
            .Where(nq => nq.Question!.IsActive)
            .Select(nq => nq.LearnNodeId).Distinct().ToListAsync()).ToHashSet();

    // Finds a node, whether this user may play it, and which playable node comes next.
    private async Task<(LearnNode? node, bool unlocked, LearnNode? next)> Locate(int userId, int nodeId)
    {
        // Only published sections are part of the path, so a node in a hidden
        // section cannot be reached by asking for its id directly.
        var all = await _db.LearnNodes
            .Where(n => n.LearnSection!.IsPublished)
            .OrderBy(n => n.LearnSection!.SortOrder).ThenBy(n => n.SortOrder)
            .ToListAsync();
        var i = all.FindIndex(n => n.Id == nodeId);
        if (i < 0) return (null, false, null);

        var playable = await PlayableNodeIdsAsync();

        // Walk back to the nearest previous node that actually has questions.
        // Placeholder nodes with no questions do not lock the ones behind them.
        var previous = -1;
        for (var p = i - 1; p >= 0; p--)
        {
            if (playable.Contains(all[p].Id)) { previous = p; break; }
        }

        // A lesson the learner has already finished stays replayable, even if new
        // content was inserted before it later (for example the practice node).
        // Without this, a completed lesson can show as Completed on the path but
        // refuse to open because its new predecessor has not been played yet.
        var alreadyDone = await _db.UserNodeProgress.AnyAsync(p =>
            p.UserId == userId && p.LearnNodeId == nodeId && p.Status == ProgressStatus.Completed);

        var unlocked = alreadyDone || previous < 0 || await _db.UserNodeProgress.AnyAsync(p =>
            p.UserId == userId && p.LearnNodeId == all[previous].Id && p.Status == ProgressStatus.Completed);

        // "Next" means the next node the learner can actually play, not simply
        // the next row. Otherwise a placeholder would be reported as the next
        // lesson even though the path shows it as locked.
        var next = all.Skip(i + 1).FirstOrDefault(n => playable.Contains(n.Id));
        return (all[i], unlocked, next);
    }

    // Does this node have a question the learner can actually be asked? A node
    // without one is a placeholder and cannot be played.
    private async Task<bool> HasQuestions(int nodeId) =>
        await _db.NodeQuestions.AnyAsync(nq => nq.LearnNodeId == nodeId && nq.Question!.IsActive);

    [HttpGet("path")]
    public async Task<IActionResult> GetPath()
    {
        var user = await _me.GetAsync();
        var done = await _db.UserNodeProgress
            .Where(p => p.UserId == user.Id && p.Status == ProgressStatus.Completed)
            .Select(p => p.LearnNodeId).ToListAsync();

        var sections = await _db.LearnSections
            .Where(s => s.IsPublished)
            .OrderBy(s => s.SortOrder)
            .Select(s => new
            {
                s.Id, s.Title, s.IsPublished,
                Nodes = s.Nodes.OrderBy(n => n.SortOrder)
                    .Select(n => new { n.Id, n.Title, n.Subtitle, n.NodeType, n.XpReward, n.CoinReward })
                    .ToList()
            })
            .ToListAsync();

        // Nodes that have no questions yet are placeholders. They must not block
        // the node after them, otherwise an unfinished placeholder would lock the
        // rest of the path for good.
        var withQuestions = await PlayableNodeIdsAsync();

        var prevDone = true;   // the very first node starts unlocked
        var output = new List<object>();
        foreach (var s in sections)
        {
            var nodes = new List<object>();
            foreach (var n in s.Nodes)
            {
                var isDone = done.Contains(n.Id);
                var playable = withQuestions.Contains(n.Id);

                // A node with no questions is a placeholder. It cannot be played,
                // so it is reported as locked - otherwise the learner would be
                // sent to a lesson that has nothing in it. It still does not
                // block the nodes behind it.
                var status = !playable ? "Locked"
                           : isDone ? "Completed"
                           : prevDone ? "Unlocked" : "Locked";

                nodes.Add(new { n.Id, n.Title, n.Subtitle, n.NodeType, status, n.XpReward, n.CoinReward });
                if (playable) prevDone = isDone;
            }
            output.Add(new { s.Id, s.Title, s.IsPublished, nodes });
        }
        return Ok(output);
    }

    [HttpGet("nodes/{nodeId}")]
    public async Task<IActionResult> GetNode(int nodeId)
    {
        var user = await _me.GetAsync();
        var (node, unlocked, _) = await Locate(user.Id, nodeId);
        if (node == null) return NotFound(new { error = "Lesson not found." });
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

        // A node with no questions has nothing to play. The path reports it as
        // locked, so this only answers a direct request - but it must never
        // hand the browser an empty lesson.
        if (!await HasQuestions(nodeId))
            return NotFound(new { error = "This lesson has no questions yet." });

        // AnswerKey, Explanation and Hint are never selected here.
        var questions = await _db.NodeQuestions
            .Where(nq => nq.LearnNodeId == nodeId && nq.Question!.IsActive)
            .OrderBy(nq => nq.SortOrder)
            .Select(nq => new
            {
                nq.Question!.Id, nq.Question!.Type, nq.Question!.Prompt,
                nq.Question!.CodeSnippet, nq.Question!.Payload
            })
            .ToListAsync();

        return Ok(new
        {
            node.Id, node.Title, node.IntroText, node.OutroText,
            questions = questions.Select(q => new
            {
                q.Id, q.Type, q.Prompt, q.CodeSnippet,
                payload = JsonSerializer.Deserialize<JsonElement>(q.Payload)
            })
        });
    }

    [HttpPost("questions/{questionId}/check")]
    public async Task<IActionResult> Check(int questionId, [FromBody] AnswerRequest req)
    {
        if (req.Answer.ValueKind == JsonValueKind.Undefined)
            return BadRequest(new { error = "Missing answer." });

        var user = await _me.GetAsync();
        var (node, unlocked, _) = await Locate(user.Id, req.NodeId);
        if (node == null) return NotFound(new { error = "Lesson not found." });
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

        // Only an active question linked to this node can be answered; an
        // inactive one is not part of the lesson any more.
        var inNode = await _db.NodeQuestions
            .AnyAsync(nq => nq.LearnNodeId == req.NodeId && nq.QuestionId == questionId
                            && nq.Question!.IsActive);
        if (!inNode) return BadRequest(new { error = "Question is not part of this node." });

        var q = await _db.Questions.FindAsync(questionId);
        if (q == null) return NotFound(new { error = "Question not found." });

        var code = req.Answer.ValueKind == JsonValueKind.Object
            && req.Answer.TryGetProperty("code", out var c)
            && c.ValueKind == JsonValueKind.String
                ? c.GetString()
                : null;

        var compilerEnabled = _config.GetValue<bool>("Practice:EnableCompiler");

        RunResult? run = null;
        var runnerFailed = false;

        if (q.Type == QuestionType.Project)
        {
            // The Final Test is graded by compiling and running the whole project.
            if (!compilerEnabled)
                return StatusCode(503, new
                {
                    error = "The Final Test needs the Java compiler, but it is turned off for this demo."
                });

            // Nothing can be graded without code, and a project larger than the
            // runner accepts is refused instead of being silently marked wrong.
            if (string.IsNullOrWhiteSpace(code))
                return BadRequest(new { error = "Paste your project code before checking it." });
            if (code.Length > JavaRunnerService.MaxCodeChars)
                return BadRequest(new
                {
                    error = $"Your project code is longer than {JavaRunnerService.MaxCodeChars} characters. Shorten it and try again."
                });

            if (!_runner.CompilerAvailable)
                return StatusCode(503, new
                {
                    error = "The Java compiler is not installed or could not be found on this server."
                });

            if (!_codeLimiter.TryAcquire(user.Id))
                return StatusCode(429, new
                {
                    error = "Too many code runs. Please wait a minute and try again."
                });

            try { run = await _runner.CompileAndRunAsync(code); }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Java runner failed: " + ex.Message);
                runnerFailed = true;
            }

            if (runnerFailed)
                return StatusCode(503, new { error = "We couldn't run your code right now." });
            if (run?.Stage == RunStage.Unavailable)
                return StatusCode(503, new
                {
                    error = "The Java compiler is not installed or could not be found on this server."
                });
        }

        var correct = q.Type == QuestionType.Project
            ? run?.Stage == RunStage.Ok && ProjectChecker.IsCorrect(code!, run.StdOut)
            : AnswerChecker.IsCorrect(q, req.Answer);

        _db.QuestionAttempts.Add(new QuestionAttempt
        {
            UserId = user.Id, QuestionId = q.Id, LearnNodeId = req.NodeId,
            IsCorrect = correct, SubmittedAnswer = req.Answer.GetRawText()
        });
        await _db.SaveChangesAsync();

        var key = JsonSerializer.Deserialize<JsonElement>(q.AnswerKey);
        var praise  = key.TryGetProperty("correctMessage", out var m) ? m.GetString() : null;
        var expectedOutput = key.TryGetProperty("output", out var o) ? o.GetString() : null;

        if (correct)
        {
            return Ok(new
            {
                correct = true,
                message = praise,
                error = (string?)null,
                output = q.Type == QuestionType.Project ? run?.StdOut : expectedOutput
            });
        }

        // Wrong answer: if this is a practice question that sent code, compile
        // it to explain what Java objected to. The compiler is optional and can
        // be switched off with Practice:EnableCompiler.
        string? error = null;
        string? shown = null;
        var help = q.Explanation;

        if (compilerEnabled && !runnerFailed && run == null
            && JavaRunnerService.IsRunnableCode(code))
        {
            if (!_runner.CompilerAvailable)
            {
                error = "The Java compiler is not installed or could not be found on this server.";
                help = "Your code is fine. Ask your teacher to install a JDK and try again.";
            }
            else if (!_codeLimiter.TryAcquire(user.Id))
            {
                error = "Too many code runs. Please wait a minute and try again.";
                help = "Your code is fine. Give the server a moment, then run it again.";
            }
            else
            {
                try
                {
                    run = await _runner.CompileAndRunAsync(code);
                }
                catch (Exception ex)
                {
                    // javac or java could not start: no JDK on PATH and no Java:BinPath.
                    // The real cause (missing JDK) belongs in the server log, not in
                    // the learner's feedback.
                    Console.Error.WriteLine("Java runner failed: " + ex.Message);
                    error = "We couldn't run your code right now.";
                    help = "Your code is fine. Please try again in a moment.";
                }
            }
        }

        if (run != null && error == null)
        {
            switch (run.Stage)
            {
                case RunStage.CompileError:
                    var friendly = await _friendly.TranslateAsync(run.StdErr, code!);
                    error = friendly.Line is int line ? $"Line {line}: {friendly.Message}" : friendly.Message;
                    help = friendly.Help;
                    break;
                case RunStage.Ok:
                    shown = run.StdOut;   // compiles, but the result is wrong
                    break;
                case RunStage.Unavailable:
                    error = "The Java compiler is not installed or could not be found on this server.";
                    help = "Your code is fine. Ask your teacher to install a JDK and try again.";
                    break;
                case RunStage.Busy:
                    error = "The server is busy right now.";
                    help = "Wait a few seconds and try again.";
                    break;
                case RunStage.CompileTimedOut:
                case RunStage.RunTimedOut:
                    error = "Your code took too long to run.";
                    help = "Check for a loop that never ends.";
                    break;
                case RunStage.RuntimeError:
                    error = "Your program stopped because of an error.";
                    help = "Read your code again and check what each line does.";
                    break;
            }
        }

        return Ok(new
        {
            correct = false,
            message = help,
            error,
            output = shown
        });
    }

    [HttpPost("nodes/{nodeId}/complete")]
    public async Task<IActionResult> Complete(int nodeId)
    {
        // One completion per player at a time, so a double-click cannot pay the
        // same lesson twice or insert the same badge twice.
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        var (node, unlocked, next) = await Locate(user.Id, nodeId);
        if (node == null) return NotFound(new { error = "Lesson not found." });
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

        var questionIds = await _db.NodeQuestions
            .Where(nq => nq.LearnNodeId == nodeId && nq.Question!.IsActive).Select(nq => nq.QuestionId).ToListAsync();
        if (questionIds.Count == 0)
            return BadRequest(new { error = "This lesson has no questions yet." });

        // Only answers given since the last completion count, so a replay must be played again.
        var progress = await _db.UserNodeProgress.FindAsync(user.Id, nodeId);
        var since = progress?.LastPlayedAt ?? DateTime.MinValue;

        var correctIds = await _db.QuestionAttempts
            .Where(a => a.UserId == user.Id && a.LearnNodeId == nodeId && a.IsCorrect && a.CreatedAt > since)
            .Select(a => a.QuestionId).Distinct().ToListAsync();

        // A double-clicked Finish button, or a retry after a dropped response,
        // arrives with no new answers and a node that is already complete. Reply
        // with the normal "replay" payload instead of failing or paying again.
        if (progress?.Status == ProgressStatus.Completed && correctIds.Count == 0)
        {
            var ranksNow = await _db.Ranks.ToListAsync();
            var rankNow = RankCalculator.For(user.TotalXp, ranksNow);
            return Ok(new
            {
                xpBefore = user.TotalXp, xpAfter = user.TotalXp, xpEarned = 0,
                rankBefore = rankNow.Name, rankAfter = rankNow.Name,
                rankIcon = "/rank titles/" + rankNow.IconFile,
                rankMinXp = rankNow.RankMinXp, rankMaxXp = rankNow.RankMaxXp,
                coinsEarned = 0, streakBonus = 0, coinsTotal = user.Coins,
                badgeEarned = false, firstTime = false,
                title = node.Title,
                streak = user.CurrentStreak,
                nextNodeId = next?.Id,
                outroText = node.OutroText
            });
        }

        if (questionIds.Any(id => !correctIds.Contains(id)))
            return BadRequest(new { error = "Answer every question correctly first." });

        var ranks = await _db.Ranks.ToListAsync();
        var xpBefore = user.TotalXp;
        var rankBefore = RankCalculator.For(xpBefore, ranks);

        // Rewards are only ever paid once per node. A repeat play still has to answer
        // every question correctly again, but it earns no XP and no coins, so a learner
        // cannot farm the same lesson for unlimited money.
        var firstTime = progress == null || progress.Status != ProgressStatus.Completed;
        var xp = firstTime ? node.XpReward : 0;
        var coins = firstTime ? node.CoinReward : 0;

        user.TotalXp += xp;
        user.XpUpdatedAt = DateTime.UtcNow;
        user.Coins += coins;

        var streakBonus = StreakService.RecordActivity(user);

        // A badge is earned the first time a lesson is finished, and only then.
        var alreadyHadBadge = await _db.UserBadges
            .AnyAsync(x => x.UserId == user.Id && x.LearnNodeId == nodeId);
        var badgeEarned = false;
        if (firstTime && !alreadyHadBadge)
        {
            _db.UserBadges.Add(new UserBadge { UserId = user.Id, LearnNodeId = nodeId });
            badgeEarned = true;
        }
        if (progress == null)
        {
            progress = new UserNodeProgress { UserId = user.Id, LearnNodeId = nodeId };
            _db.UserNodeProgress.Add(progress);
        }
        progress.Status = ProgressStatus.Completed;
        progress.TimesCompleted++;
        progress.LastPlayedAt = DateTime.UtcNow;

        var rankAfter = RankCalculator.For(user.TotalXp, ranks);
        if (firstTime)
            NotificationService.Add(
                _db, user.Id,
                $"You finished {node.Title}. +{xp} XP, +{coins} coins.",
                "🎉", "lesson");
        if (streakBonus > 0)
            NotificationService.Add(
                _db, user.Id,
                $"You reached a {user.CurrentStreak}-day streak. +{streakBonus} coins.",
                "🔥", "streak");
        if (rankAfter.Name != rankBefore.Name)
            NotificationService.Add(
                _db, user.Id,
                $"You reached the {rankAfter.Name} rank!",
                "⭐", "rank");

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            xpBefore, xpAfter = user.TotalXp, xpEarned = xp,
            rankBefore = rankBefore.Name, rankAfter = rankAfter.Name,
            rankIcon = "/rank titles/" + rankAfter.IconFile,
            rankMinXp = rankAfter.RankMinXp, rankMaxXp = rankAfter.RankMaxXp,
            coinsEarned = coins, streakBonus, coinsTotal = user.Coins,
            badgeEarned, firstTime,
            title = node.Title,
            streak = user.CurrentStreak,
            nextNodeId = next?.Id,
            outroText = node.OutroText
        });
    }
}