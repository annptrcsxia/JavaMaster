using JavaMaster.Api.Constants;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/auth")]
[AllowAnonymous]
public class AuthController : ControllerBase
{
    private const string UsernameTakenError = "That username is already taken.";
    private const string InvalidLoginError = "Invalid username or password.";

    // One throwaway hash for the whole process, so a login for an unknown
    // username still does a password check instead of returning early.
    private static readonly User DummyUser = new();
    private static readonly string DummyPasswordHash =
        new PasswordHasher<User>().HashPassword(DummyUser, "not-a-real-password");

    private readonly AppDbContext _db;
    private readonly LoginThrottle _throttle;
    private readonly IAuthCookieService _auth;
    private readonly PasswordHasher<User> _hasher = new();

    public AuthController(AppDbContext db, LoginThrottle throttle, IAuthCookieService auth)
    {
        _db = db;
        _throttle = throttle;
        _auth = auth;
    }

    public record SignupRequest(string? Username, string? Password);
    public record LoginRequest(string? Username, string? Password, bool? Remember);

    [HttpPost("signup")]
    [EnableRateLimiting(AuthPolicies.Auth)]
    public async Task<IActionResult> Signup([FromBody] SignupRequest? req)
    {
        var username = (req?.Username ?? "").Trim();
        var password = req?.Password ?? "";

        if (!UsernamePolicy.TryValidate(username, out var usernameError))
            return BadRequest(new { error = usernameError });
        if (!PasswordPolicy.TryValidate(password, out var passwordError))
            return BadRequest(new { error = passwordError });

        var normalized = UsernamePolicy.Normalize(username);
        var taken = await _db.Users.AnyAsync(u =>
            u.Username != null && u.Username.ToLower() == normalized);
        if (taken)
            return Conflict(new { error = UsernameTakenError });

        var user = new User
        {
            Username = username,
            FullName = username,
            MicrosoftObjectId = "local:" + normalized,
            Email = normalized + "@javamaster.local",
            SecurityStamp = AuthCookieService.NewSecurityStamp(),
            Coins = GameRules.StartingCoins
        };
        user.PasswordHash = _hasher.HashPassword(user, password);

        // The account and its starting kit are committed together, so a failure
        // cannot leave a player who signed up but never got their items.
        await using var tx = await _db.Database.BeginTransactionAsync();

        _db.Users.Add(user);
        await StartingKit.AddToAsync(_db, user);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (UserUniqueness.IsUsernameTaken(ex))
        {
            // Two sign-ups can race for the same username. The unique index lets
            // only one win, and the other is told the name is taken.
            return Conflict(new { error = UsernameTakenError });
        }

        await tx.CommitAsync();
        await _auth.SignInAsync(user, persistent: false);

        return Ok(new { user = Profile(user) });
    }

    [HttpPost("login")]
    [EnableRateLimiting(AuthPolicies.Auth)]
    public async Task<IActionResult> Login([FromBody] LoginRequest? req)
    {
        var username = (req?.Username ?? "").Trim();
        var password = req?.Password ?? "";
        var key = username.ToLowerInvariant();

        // A locked username is refused before the password is even checked.
        if (key.Length > 0 && _throttle.IsLocked(key))
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                error = "Too many failed attempts. Please wait 15 minutes and try again."
            });

        var user = await _db.Users.FirstOrDefaultAsync(u =>
            u.Username != null && u.Username.ToLower() == key && !u.IsDeleted);

        if (user == null)
            return RejectLogin(key, password, alreadyChecked: false);

        // The row lock keeps the hash and stamp read below from going stale, so
        // a login that rehashes the password cannot overwrite a password change
        // made in another browser at the same moment.
        await using var tx = await _db.Database.BeginTransactionAsync();

        await UserRowLock.LockAsync(_db, user.Id);
        var entry = _db.Entry(user);
        await entry.ReloadAsync();

        // The reload is what sees a name change made in another browser, and it
        // leaves the entry detached if the row no longer exists. Either way this
        // is no longer a login for the name that was asked for.
        if (entry.State == EntityState.Detached
            || user.IsDeleted
            || !string.Equals(user.Username, username, StringComparison.OrdinalIgnoreCase))
            return RejectLogin(key, password, alreadyChecked: false);

        var storedHash = user.PasswordHash;
        if (string.IsNullOrEmpty(storedHash))
            return RejectLogin(key, password, alreadyChecked: false);

        // A password that could never pass the sign-up rules is refused before
        // the hasher spends time on it.
        var result = password.Length > PasswordPolicy.MaxLength
            ? PasswordVerificationResult.Failed
            : _hasher.VerifyHashedPassword(user, storedHash, password);

        if (result == PasswordVerificationResult.Failed)
            return RejectLogin(key, password, alreadyChecked: true);

        _throttle.Reset(key);

        var needsSave = false;

        // A password hash created with older settings is upgraded on the next
        // successful login, so the stored hash gets stronger over time.
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _hasher.HashPassword(user, password);
            needsSave = true;
        }

        // Accounts created before the stamp existed get one on first login.
        if (string.IsNullOrEmpty(user.SecurityStamp))
        {
            user.SecurityStamp = AuthCookieService.NewSecurityStamp();
            needsSave = true;
        }

        if (needsSave) await _db.SaveChangesAsync();
        await tx.CommitAsync();

        await _auth.SignInAsync(user, req?.Remember == true);

        return Ok(new { user = Profile(user) });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await _auth.SignOutAsync();
        return Ok();
    }

    // The sign-up checklist can read the rules instead of hardcoding them.
    [HttpGet("password-policy")]
    public IActionResult GetPasswordPolicy() => Ok(PasswordPolicy.Describe());

    // One answer for every failed login, plus one password check when the
    // account does not exist, so the body and the hash work are the same either
    // way. Only the hash work is equalized, not the whole request.
    private IActionResult RejectLogin(string key, string password, bool alreadyChecked)
    {
        if (!alreadyChecked && password.Length <= PasswordPolicy.MaxLength)
            _hasher.VerifyHashedPassword(DummyUser, DummyPasswordHash, password);

        if (key.Length is > 0 and <= UsernamePolicy.MaxLength)
            _throttle.RecordFailure(key);

        return Unauthorized(new { error = InvalidLoginError });
    }

    private static object Profile(User user) => new
    {
        username = user.Username,
        fullName = user.FullName,
        email = user.Email,
        coins = user.Coins,
        onboarded = user.OnboardedAt != null
    };
}
