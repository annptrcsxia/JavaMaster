using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JavaMaster.Api.Services;
using System.Text.Json;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/play")]
public class PlayController : ControllerBase
{
    private readonly AppDbContext _db;

    public PlayController(AppDbContext db) { _db = db; }

    public record JoinRequest(string? Code, string? Name);
    public record AnswerRequest(int Index, int Choice, JsonElement? Answer);

    // Preview card before joining
    [HttpGet("preview/{code}")]
    public async Task<IActionResult> Preview(string code)
    {
        var clean = (code ?? "").Trim();
        var row = await _db.Quizzes
            .Where(q => q.Code == clean && !q.IsArchived)
            .Select(q => new { q.Name, q.CoverNumber, q.Status, Types = q.Items.Select(i => i.Type).ToList() })
            .FirstOrDefaultAsync();
        if (row == null) return NotFound(new { error = "No quiz matches that code." });
        if (row.Status == "fin") return BadRequest(new { error = "This quiz already ended." });

        var set = row.Types.ToHashSet();
        return Ok(new
        {
            name = row.Name,
            cover = row.CoverNumber,
            items = row.Types.Count,
            types = GameRules.DeckQuestionTypes.Where(set.Contains).ToArray()
        });
    }

    // Student enters code + name
    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinRequest req)
    {
        var code = (req.Code ?? "").Trim();
        var name = (req.Name ?? "").Trim();

        if (name.Length == 0) return BadRequest(new { error = "Enter your name." });
        if (name.Length > 30) return BadRequest(new { error = "Name can be at most 30 characters." });

        var quiz = await _db.Quizzes.FirstOrDefaultAsync(q => q.Code == code && !q.IsArchived);
        if (quiz == null) return NotFound(new { error = "No quiz matches that code." });
        if (quiz.Status == "fin") return BadRequest(new { error = "This quiz already ended." });

        if (await _db.QuizPlayers.AnyAsync(p => p.QuizId == quiz.Id && p.Name == name))
            return Conflict(new { error = "That name is taken in this quiz." });

        var player = new QuizPlayer { QuizId = quiz.Id, Name = name };
        _db.QuizPlayers.Add(player);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new { error = "That name is taken in this quiz." }); }

        return Ok(new { playerId = player.Id, quizId = quiz.Id, quizName = quiz.Name, status = quiz.Status });
    }

    // Student lobby polls this. status "live" = go play.
    // Student polls this every second.
        // Student polls this every second.
    [HttpGet("{playerId:int}/state")]
    public async Task<IActionResult> State(int playerId)
    {
        var p = await _db.QuizPlayers.Include(x => x.Quiz).FirstOrDefaultAsync(x => x.Id == playerId);
        if (p == null) return NotFound(new { error = "Player not found." });
        var quiz = p.Quiz!;

        Dictionary<string, object?>? question = null;
        if (quiz.Status == "live" && quiz.CurrentIndex >= 0 && quiz.QuestionStartedAt != null)
        {
            var item = await _db.QuizItems
                .FirstOrDefaultAsync(i => i.QuizId == quiz.Id && i.Position == quiz.CurrentIndex);
            if (item != null && QuizLive.IsLive(item.Type))
            {
                var mine = await _db.QuizAnswers
                    .FirstOrDefaultAsync(a => a.PlayerId == p.Id && a.ItemPosition == item.Position);
                var elapsed = (DateTime.UtcNow - quiz.QuestionStartedAt.Value).TotalSeconds;
                var left = Math.Max(0, (int)Math.Ceiling(item.TimerSeconds - elapsed));

                var q = new Dictionary<string, object?>
                {
                    ["index"] = item.Position,
                    ["type"] = item.Type,
                    ["text"] = item.Question,
                    ["timer"] = item.TimerSeconds,
                    ["timeLeft"] = left,
                    ["answered"] = mine != null,
                    ["choice"] = mine?.Choice,
                    ["revealed"] = quiz.Revealed,
                    ["wasCorrect"] = quiz.Revealed && mine != null ? mine.IsCorrect : (bool?)null
                };
                foreach (var kv in QuizLive.View(item)) q[kv.Key] = kv.Value;

                if (quiz.Revealed)
                {
                    q["correct"] = QuizLive.IsChoice(item.Type) ? QuizLive.Read(item).Correct : (int?)null;
                    q["answerText"] = QuizLive.AnswerText(item);
                }
                question = q;
            }
        }

        var order = await _db.QuizPlayers
            .Where(x => x.QuizId == quiz.Id)
            .OrderByDescending(x => x.Score).ThenBy(x => x.JoinedAt)
            .Select(x => x.Id)
            .ToListAsync();

        return Ok(new
        {
            name = p.Name,
            quizName = quiz.Name,
            status = quiz.Status,
            score = p.Score,
            rank = order.IndexOf(p.Id) + 1,
            players = order.Count,
            question
        });
    }

    [HttpPost("{playerId:int}/answer")]
    public async Task<IActionResult> Answer(int playerId, [FromBody] AnswerRequest req)
    {
        var p = await _db.QuizPlayers.Include(x => x.Quiz).FirstOrDefaultAsync(x => x.Id == playerId);
        if (p == null) return NotFound(new { error = "Player not found." });
        var quiz = p.Quiz!;

        if (quiz.Status != "live" || quiz.CurrentIndex != req.Index || quiz.Revealed || quiz.QuestionStartedAt == null)
            return BadRequest(new { error = "This question is closed." });

        var item = await _db.QuizItems
            .FirstOrDefaultAsync(i => i.QuizId == quiz.Id && i.Position == req.Index);
        if (item == null || !QuizLive.IsLive(item.Type))
            return BadRequest(new { error = "This question is closed." });

        var elapsed = (DateTime.UtcNow - quiz.QuestionStartedAt.Value).TotalSeconds;
        if (elapsed > item.TimerSeconds + 2)
            return BadRequest(new { error = "Time is up." });

        if (QuizLive.IsChoice(item.Type))
        {
            var count = QuizLive.Read(item).Options.Length;
            if (req.Choice < 0 || req.Choice >= count)
                return BadRequest(new { error = "Pick one of the options." });
        }
        else if (req.Answer == null)
        {
            return BadRequest(new { error = "Send your answer." });
        }

        var isCorrect = QuizLive.Grade(item, req.Choice, req.Answer);
        _db.QuizAnswers.Add(new QuizAnswer
        {
            QuizId = quiz.Id,
            PlayerId = p.Id,
            ItemPosition = req.Index,
            Choice = req.Choice,
            AnswerJson = req.Answer?.GetRawText(),
            IsCorrect = isCorrect,
            Points = isCorrect ? 100 : 0
        });
        if (isCorrect) p.Score += 100;

        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new { error = "You already answered." }); }

        return Ok(new { ok = true });
    }
}