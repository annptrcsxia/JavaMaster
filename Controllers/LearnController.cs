using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/learn")]
public class LearnController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;
    private readonly JavaRunnerService _runner;
    private readonly FriendlyErrorService _friendly;
    public LearnController(AppDbContext db, ICurrentUserService me,
                           JavaRunnerService runner, FriendlyErrorService friendly)
    { _db = db; _me = me; _runner = runner; _friendly = friendly; }

    public record AnswerRequest(int NodeId, JsonElement Answer);

    // Finds a node, whether this user may play it, and which node comes next.
    // One shared rule (LearnRules): a node is open only when the node before it is Completed.
    private Task<(LearnNode? node, bool unlocked, LearnNode? next)> Locate(int userId, int nodeId)
        => LearnRules.LocateAsync(_db, userId, nodeId);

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

        // Exactly ONE node is Unlocked: the first node that is not Completed.
        // Every node after it stays Locked until that node is Completed (practice nodes included).
        var foundCurrent = false;
        var output = new List<object>();
        foreach (var s in sections)
        {
            var nodes = new List<object>();
            foreach (var n in s.Nodes)
            {
                string status;
                if (done.Contains(n.Id)) status = "Completed";
                else if (!foundCurrent) { status = "Unlocked"; foundCurrent = true; }
                else status = "Locked";

                nodes.Add(new { n.Id, n.Title, n.Subtitle, n.NodeType, status, n.XpReward, n.CoinReward });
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
        if (node == null) return NotFound();
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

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
        if (node == null) return NotFound();
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

        var inNode = await _db.NodeQuestions
            .AnyAsync(nq => nq.LearnNodeId == req.NodeId && nq.QuestionId == questionId);
        if (!inNode) return BadRequest(new { error = "Question is not part of this node." });

        var q = await _db.Questions.FindAsync(questionId);
        if (q == null) return NotFound();

        RunResult? run = null;
        var runnerFailed = false;
        bool correct;
        if (q.Type == QuestionType.Project)
        {
            var src = req.Answer.TryGetProperty("code", out var pc) && pc.ValueKind == JsonValueKind.String
                ? pc.GetString() : null;
            if (!string.IsNullOrWhiteSpace(src) && src.Length <= 5000)
            {
                try { run = await _runner.CompileAndRunAsync(src); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Java runner failed: " + ex.Message);
                    runnerFailed = true;
                }
            }
            correct = run?.Stage == RunStage.Ok && ProjectChecker.IsCorrect(src!, run.StdOut);
        }
        else correct = AnswerChecker.IsCorrect(q, req.Answer);
        _db.QuestionAttempts.Add(new QuestionAttempt
        {
            UserId = user.Id, QuestionId = q.Id, LearnNodeId = req.NodeId,
            IsCorrect = correct, SubmittedAnswer = req.Answer.GetRawText()
        });
        await _db.SaveChangesAsync();

        var key = JsonSerializer.Deserialize<JsonElement>(q.AnswerKey);
        var praise  = key.TryGetProperty("correctMessage", out var m) ? m.GetString() : null;
        var output  = key.TryGetProperty("output", out var o) ? o.GetString() : null;

        if (correct)
            return Ok(new { correct = true, message = praise, error = (string?)null, output = run?.StdOut ?? output });

        // Wrong answer: compile the learner's code to find out why.
        var code = req.Answer.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString() : null;
        string? error = null, shown = null;
        var help = q.Explanation;

        if (!string.IsNullOrWhiteSpace(code) && code.Length <= 5000)
        {
            if (run == null && !runnerFailed)   // Project already ran above
            {
                try { run = await _runner.CompileAndRunAsync(code); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Java runner failed: " + ex.Message);
                    runnerFailed = true;
                }
            }
            if (runnerFailed)
            {
                error = "We couldn't run your code right now.";
                help = "Your code is fine. Please try again in a moment.";
            }

            if (run != null)
            {
                switch (run.Stage)
                {
                    case RunStage.CompileError:
                        var f = await _friendly.TranslateAsync(run.StdErr, code);
                        error = f.Line is int n ? $"Line {n}: {f.Message}" : f.Message;
                        help = f.Help;
                        break;
                    case RunStage.Ok:
                        shown = run.StdOut;   // compiles, but wrong result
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
        }

        return Ok(new { correct = false, message = help, error, output = shown });
    }

    [HttpPost("nodes/{nodeId}/complete")]
    public async Task<IActionResult> Complete(int nodeId)
    {
        var user = await _me.GetAsync();
        var (node, unlocked, next) = await Locate(user.Id, nodeId);
        if (node == null) return NotFound();
        if (!unlocked) return StatusCode(403, new { error = "This node is locked." });

        // Only answers given since the last completion count, so a replay must be played again.
        var progress = await _db.UserNodeProgress.FindAsync(user.Id, nodeId);
        var since = progress?.LastPlayedAt ?? DateTime.MinValue;

        // Every node, practice included, is passed by answering every question correctly.
        // Practice answers are checked by /questions/{id}/check, which records QuestionAttempts.
        var questionIds = await _db.NodeQuestions
            .Where(nq => nq.LearnNodeId == nodeId && nq.Question!.IsActive)
            .Select(nq => nq.QuestionId).ToListAsync();
        if (questionIds.Count == 0)
            return BadRequest(new { error = "This node has no questions yet." });

        var correctIds = await _db.QuestionAttempts
            .Where(a => a.UserId == user.Id && a.LearnNodeId == nodeId && a.IsCorrect && a.CreatedAt > since)
            .Select(a => a.QuestionId).Distinct().ToListAsync();
        if (questionIds.Any(id => !correctIds.Contains(id)))
            return BadRequest(new { error = "Answer every question correctly first." });

        var ranks = await _db.Ranks.ToListAsync();
        var xpBefore = user.TotalXp;
        var rankBefore = RankCalculator.For(xpBefore, ranks);

        // Rewards are only ever paid once per node. A repeat play still has to pass again,
        // but it earns no XP and no coins, so a learner cannot farm the same lesson.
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
        await _db.SaveChangesAsync();

        var rankAfter = RankCalculator.For(user.TotalXp, ranks);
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