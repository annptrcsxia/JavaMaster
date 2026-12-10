using System.Security.Claims;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthController(AppDbContext db) => _db = db;

    public record SignupRequest(string? Username, string? Password);
    public record LoginRequest(string? Username, string? Password, bool? Remember);

    [HttpPost("signup")]
    public async Task<IActionResult> Signup(SignupRequest req)
    {
        var username = (req.Username ?? "").Trim();
        var password = req.Password ?? "";

        if (username.Length < 3 || username.Length > 30)
            return BadRequest(new { error = "Username must be 3 to 30 characters." });
        if (password.Length < 6)
            return BadRequest(new { error = "Password must be at least 6 characters." });
        if (await _db.Users.AnyAsync(u => u.Username == username))
            return Conflict(new { error = "That username is already taken." });

        var user = new User
        {
            Username = username,
            FullName = username,
            MicrosoftObjectId = "local:" + username.ToLowerInvariant(),
            Email = username.ToLowerInvariant() + "@javamaster.local",
            Coins = GameRules.StartingCoins
        };
        user.PasswordHash = _hasher.HashPassword(user, password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        await StartingKit.GiveAsync(_db, user);

        return Ok(new { username = user.Username });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest req)
    {
        var username = (req.Username ?? "").Trim();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Username == username && !u.IsDeleted);

        var ok = user != null
                 && user.PasswordHash != null
                 && _hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password ?? "")
                    != PasswordVerificationResult.Failed;
        if (!ok)
            return Unauthorized(new { error = "Invalid username or password." });

        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user!.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username!)
        }, CookieAuthenticationDefaults.AuthenticationScheme);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));

        return Ok(new
        {
            user = new { username = user.Username, fullName = user.FullName, email = user.Email, coins = user.Coins }
        });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok();
    }
}