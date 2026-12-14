using JavaMaster.Api.Constants;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Controllers;

[ApiController]
[Route("api/me")]
public class MeController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _me;
    private readonly IAuthCookieService _auth;
    private readonly PasswordHasher<User> _hasher = new();

    public MeController(AppDbContext db, ICurrentUserService me, IAuthCookieService auth)
    {
        _db = db;
        _me = me;
        _auth = auth;
    }

    // The avatars the app ships with. A profile can only point at one of these,
    // so a bad path can never end up in the navbar of every page.
    private static readonly string[] Avatars =
    {
        "/avatars/Avatar 1.png", "/avatars/Avatar 2.png", "/avatars/Avatar 3.png",
        "/avatars/Avatar 4.png", "/avatars/Avatar 5.png", "/avatars/Avatar 6.png",
        "/avatars/Avatar 7.png", "/avatars/Avatar 8.png", "/avatars/Avatar 9.png"
    };

    public const string DefaultAvatar = "/avatars/Avatar 1.png";

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        var user = await _me.GetAsync();
        var ranks = await _db.Ranks.ToListAsync();
        var rank = RankCalculator.For(user.TotalXp, ranks);

        var inventory = await _db.UserInventory
            .Where(i => i.UserId == user.Id)
            .Select(i => new { i.ShopItem!.Code, i.Quantity })
            .ToListAsync();
        var repairs = inventory.FirstOrDefault(i => i.Code == "STREAK_REPAIR")?.Quantity ?? 0;

        // Badges earned by finishing lessons for the first time
        var badges = await _db.UserBadges.CountAsync(x => x.UserId == user.Id);

        // Streak days are counted in the configured app timezone.
        var today = StreakService.Today();

        // Seconds until the next app-timezone midnight, so the Progress
        // countdown does not depend on the browser's timezone.
        var nextMidnightUtc = StreakService.NextMidnightUtc(today);
        var secondsUntilReset = (int)Math.Max(0, (nextMidnightUtc - DateTime.UtcNow).TotalSeconds);

        var last = user.LastActivityDate;
        var alive = last != null && last >= today.AddDays(-1);   // played today or yesterday

        // Days missed since the last activity (0 while the streak is fine or already gone)
        var missedDays = 0;
        if (last != null && user.CurrentStreak > 0 && last < today.AddDays(-1))
            missedDays = today.DayNumber - last.Value.DayNumber - 1;

        var canRepairStreak = missedDays == 1 && repairs > 0;
        if (canRepairStreak)
            await AddRepairReminderAsync(today);

        return Ok(new
        {
            fullName = user.FullName,
            username = user.Username,
            email = user.Email,
            hasPassword = user.PasswordHash != null,
            school = user.School,
            grade = user.Grade,
            avatar = user.AvatarPath ?? DefaultAvatar,
            joinedDate = user.CreatedAt,
            onboarded = user.OnboardedAt != null,
            role = user.Role.ToString(),
            bestStreak = user.LongestStreak,
            coins = user.Coins,
            totalXp = user.TotalXp,
            rank = new
            {
                name = rank.Name,
                minXp = rank.RankMinXp,
                maxXp = rank.RankMaxXp,
                icon = "/rank titles/" + rank.IconFile
            },
            streak = alive ? user.CurrentStreak : 0,
            activeToday = last == today,
            serverToday = today.ToString("yyyy-MM-dd"),
            secondsUntilReset,
            missedDays,                                            // 0 = fine, 1 = repairable, 2+ = too late
            lostStreak = missedDays > 0 ? user.CurrentStreak : 0,  // the "14" in "Repair 14-day streak"
            canRepairStreak,
            inventory = inventory.ToDictionary(x => x.Code, x => x.Quantity),
            badges,
            preferences = new
            {
                musicOn = user.MusicOn,
                sfxOn = user.SfxOn,
                notifSoundOn = user.NotifSoundOn
            }
        });
    }

    private async Task AddRepairReminderAsync(DateOnly today)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);
        if (StreakService.Today() != today ||
            user.LastActivityDate != today.AddDays(-2) || user.CurrentStreak <= 0)
            return;

        var todayStartUtc = StreakService.NextMidnightUtc(today.AddDays(-1));
        var alreadyNotified = await _db.Notifications.AnyAsync(n =>
            n.UserId == user.Id && n.Type == "repair" && n.CreatedAt >= todayStartUtc);
        if (alreadyNotified)
            return;

        var hasRepair = await _db.UserInventory.AnyAsync(i =>
            i.UserId == user.Id && i.ShopItem!.Code == "STREAK_REPAIR" && i.Quantity > 0);
        if (!hasRepair)
            return;

        NotificationService.Add(
            _db, user.Id,
            $"Your {user.CurrentStreak}-day streak was broken. Repair it before you play today.",
            "☕", "repair");
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public record PreferencesRequest(bool? MusicOn, bool? SfxOn, bool? NotifSoundOn);
    public record UsernameChangeRequest(string? CurrentPassword, string? NewUsername);
    public record PasswordChangeRequest(string? CurrentPassword, string? NewPassword);
    public record DeleteAccountRequest(string? Password);
    public record ProfileRequest(string? FullName, string? School, string? Grade, string? Avatar, bool? Onboarded);
    public record UseItemRequest(string? Code, int Quantity);

    // Items that can be spent from a page. Streak repairs have their own
    // endpoint because they also change the streak date.
    private static readonly string[] UsableItems = { "HINT", "HEAL_POTION" };

    [HttpPost("items/use")]
    public async Task<IActionResult> UseItem([FromBody] UseItemRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing item." });

        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        if (!UsableItems.Contains(code))
            return BadRequest(new { error = "That item cannot be used here." });
        if (req.Quantity < 1 || req.Quantity > 10)
            return BadRequest(new { error = "Choose between 1 and 10 items." });

        // Consuming an item changes the player row, so wait for any other
        // purchase or reward for this player to finish first.
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        var item = await _db.ShopItems.FirstOrDefaultAsync(s => s.Code == code && s.IsActive);
        if (item == null) return NotFound(new { error = "Item not found." });

        var inventory = await _db.UserInventory.FindAsync(user.Id, item.Id);
        var owned = inventory?.Quantity ?? 0;
        if (owned < req.Quantity)
            return BadRequest(new
            {
                error = $"You need {req.Quantity} {item.Name}, but you have {owned}.",
                owned
            });

        inventory!.Quantity = owned - req.Quantity;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new { code, quantity = inventory.Quantity });
    }

    // Saves the sound preferences. A field that is left out stays as it is.
    [HttpPatch("preferences")]
    public async Task<IActionResult> UpdatePreferences([FromBody] PreferencesRequest? req)
    {
        if (req == null) return BadRequest(new { error = "Missing preferences." });

        var user = await _me.GetAsync();

        if (req.MusicOn is bool music) user.MusicOn = music;
        if (req.SfxOn is bool sfx) user.SfxOn = sfx;
        if (req.NotifSoundOn is bool notif) user.NotifSoundOn = notif;

        await _db.SaveChangesAsync();

        return Ok(new
        {
            musicOn = user.MusicOn,
            sfxOn = user.SfxOn,
            notifSoundOn = user.NotifSoundOn
        });
    }

    // Changes the login username. Requires the current password, keeps the
    // display name separate, and invalidates cookies on other devices.
    [HttpPost("username")]
    [EnableRateLimiting(AuthPolicies.Auth)]
    public async Task<IActionResult> ChangeUsername([FromBody] UsernameChangeRequest? req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        if (user.PasswordHash == null)
            return BadRequest(new { error = "This account does not use a password." });

        var current = req?.CurrentPassword ?? "";
        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, current)
            == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { error = "Your current password is not correct." });
        }

        if (!UsernamePolicy.TryValidate(req?.NewUsername, out var usernameError))
            return BadRequest(new { error = usernameError });

        var newUsername = req!.NewUsername!.Trim();
        if (string.Equals(newUsername, user.Username, StringComparison.Ordinal))
            return BadRequest(new { error = "That is already your username." });

        var normalized = UsernamePolicy.Normalize(newUsername);
        var taken = await _db.Users.AnyAsync(u =>
            u.Id != user.Id && u.Username != null && u.Username.ToLower() == normalized);
        if (taken)
            return Conflict(new { error = "That username is already taken." });

        user.Username = newUsername;
        if (user.MicrosoftObjectId.StartsWith("local:", StringComparison.Ordinal))
        {
            user.MicrosoftObjectId = "local:" + normalized;
            user.Email = normalized + "@javamaster.local";
        }
        user.SecurityStamp = AuthCookieService.NewSecurityStamp();

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (UserUniqueness.IsUsernameTaken(ex))
        {
            // Two changes can race for the same username, or an old account can
            // still hold the derived email. The unique index rejects the loser.
            return Conflict(new { error = "That username is already taken." });
        }
        await tx.CommitAsync();

        // Keep this browser signed in with the new name; other devices are out.
        var persistent = await _auth.WasPersistentAsync();
        await _auth.SignInAsync(user, persistent);

        return Ok(new
        {
            username = user.Username,
            fullName = user.FullName,
            email = user.Email,
            message = "Username changed. Other devices were signed out."
        });
    }

    // Changes the password and rotates the security stamp, which signs every
    // other device out. This browser is signed back in with the new stamp.
    [HttpPost("password")]
    [EnableRateLimiting(AuthPolicies.Auth)]
    public async Task<IActionResult> ChangePassword([FromBody] PasswordChangeRequest? req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        if (user.PasswordHash == null)
            return BadRequest(new { error = "This account does not use a password." });

        if (!PasswordPolicy.TryValidate(req?.NewPassword, out var policyError))
            return BadRequest(new { error = policyError });

        var current = req?.CurrentPassword ?? "";
        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, current)
            == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { error = "Your current password is not correct." });
        }

        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, req!.NewPassword!)
            != PasswordVerificationResult.Failed)
        {
            return BadRequest(new { error = "Your new password must be different from the current one." });
        }

        user.PasswordHash = _hasher.HashPassword(user, req.NewPassword!);
        user.SecurityStamp = AuthCookieService.NewSecurityStamp();
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        // Keep this browser signed in; the stamp change invalidates the others.
        var persistent = await _auth.WasPersistentAsync();
        await _auth.SignInAsync(user, persistent);

        return Ok(new { message = "Password changed. Other devices were signed out." });
    }

    // Soft-deletes the account: the row stays so decks and history keep their
    // foreign keys, but every personal field is cleared and login is disabled.
    [HttpPost("delete")]
    [EnableRateLimiting(AuthPolicies.Auth)]
    public async Task<IActionResult> DeleteAccount([FromBody] DeleteAccountRequest? req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        if (user.PasswordHash != null &&
            _hasher.VerifyHashedPassword(user, user.PasswordHash, req?.Password ?? "")
                == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { error = "Your password is not correct." });
        }

        // Personal notifications go; game history stays anonymized.
        var notifications = await _db.Notifications
            .Where(n => n.UserId == user.Id)
            .ToListAsync();
        _db.Notifications.RemoveRange(notifications);

        // Decks remain for players who already study them, but stop being public.
        var decks = await _db.Decks
            .Where(d => d.OwnerUserId == user.Id)
            .ToListAsync();
        foreach (var deck in decks) deck.Share = "private";

        user.IsDeleted = true;
        user.Username = null;
        user.PasswordHash = null;
        user.SecurityStamp = AuthCookieService.NewSecurityStamp();
        user.FullName = "Deleted player";
        user.Email = $"deleted-{user.Id}@deleted.invalid";
        user.MicrosoftObjectId = $"deleted:{user.Id}";
        user.School = null;
        user.Grade = null;
        user.AvatarPath = null;

        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        await _auth.SignOutAsync();

        return Ok(new { deleted = true });
    }

    // Saves the profile. A field that is left out stays as it is, and a field sent
    // as an empty string is cleared - so a page can change one thing without
    // having to send the whole profile back.
    [HttpPatch("profile")]
    public async Task<IActionResult> UpdateProfile([FromBody] ProfileRequest req)
    {
        await using var tx = await _db.Database.BeginTransactionAsync();
        var user = await UserRowLock.AcquireAsync(_db, _me);

        if (req.FullName != null)
        {
            var name = req.FullName.Trim();
            if (name.Length == 0)
                return BadRequest(new { error = "Your name cannot be empty." });
            if (name.Length > 100)
                return BadRequest(new { error = "That name is too long." });
            user.FullName = name;
        }

        if (req.School != null)
        {
            var school = req.School.Trim();
            if (school.Length > 100)
                return BadRequest(new { error = "That school name is too long." });
            user.School = school.Length == 0 ? null : school;
        }

        if (req.Grade != null)
        {
            var grade = req.Grade.Trim();
            if (grade.Length > 50)
                return BadRequest(new { error = "That grade is too long." });
            user.Grade = grade.Length == 0 ? null : grade;
        }

        if (req.Avatar != null)
        {
            var avatar = req.Avatar.Trim();
            if (avatar.Length == 0)
            {
                user.AvatarPath = null;                     // back to the default avatar
            }
            else if (!Avatars.Contains(avatar))
            {
                return BadRequest(new { error = "That avatar does not exist." });
            }
            else
            {
                user.AvatarPath = avatar;
            }
        }

        if (req.Onboarded == true)
            user.OnboardedAt ??= DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        return Ok(new
        {
            fullName = user.FullName,
            school = user.School,
            grade = user.Grade,
            avatar = user.AvatarPath ?? DefaultAvatar,
            onboarded = user.OnboardedAt != null
        });
    }
}
