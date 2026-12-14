using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/play")]
public class PlayController : ControllerBase
{
    private readonly AppDbContext _db;

    public PlayController(AppDbContext db) { _db = db; }

    public record JoinRequest(string? Code, string? Name);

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
    [HttpGet("{playerId:int}/state")]
    public async Task<IActionResult> State(int playerId)
    {
        var row = await _db.QuizPlayers
            .Where(p => p.Id == playerId)
            .Select(p => new { p.Name, QuizName = p.Quiz!.Name, p.Quiz.Status })
            .FirstOrDefaultAsync();
        if (row == null) return NotFound(new { error = "Player not found." });

        return Ok(new { name = row.Name, quizName = row.QuizName, status = row.Status });
    }
}