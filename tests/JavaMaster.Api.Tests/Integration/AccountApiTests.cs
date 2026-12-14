using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JavaMaster.Api.Tests.Integration;

public class AccountApiTests
{
    [Fact]
    public async Task Preferences_AreSavedOnTheServer_AndPartialUpdatesKeepTheRest()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var patch = await client.PatchAsJsonAsync("/api/me/preferences", new
        {
            musicOn = false,
            notifSoundOn = false
        });
        patch.EnsureSuccessStatusCode();

        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("musicOn").GetBoolean());
        Assert.True(body.GetProperty("sfxOn").GetBoolean());          // not sent, so unchanged
        Assert.False(body.GetProperty("notifSoundOn").GetBoolean());

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        var prefs = me.GetProperty("preferences");
        Assert.False(prefs.GetProperty("musicOn").GetBoolean());
        Assert.False(prefs.GetProperty("notifSoundOn").GetBoolean());
    }

    [Fact]
    public async Task UsernameChange_ChangesTheLoginName_AndKeepsThisBrowserSignedIn()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var changed = await client.PostAsJsonAsync("/api/me/username", new
        {
            currentPassword = ApiFactory.TestPassword,
            newUsername = "renamed.student"
        });
        changed.EnsureSuccessStatusCode();

        var body = await changed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("renamed.student", body.GetProperty("username").GetString());

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("renamed.student", me.GetProperty("username").GetString());
        Assert.Equal("Test Student", me.GetProperty("fullName").GetString());

        using var oldLogin = factory.CreateClient();
        var old = await oldLogin.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);

        using var newLogin = factory.CreateClient();
        var fresh = await newLogin.PostAsJsonAsync("/api/auth/login", new
        {
            username = "renamed.student",
            password = ApiFactory.TestPassword
        });
        fresh.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task UsernameChange_RejectsTheWrongPasswordAndDuplicateNames()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var wrong = await client.PostAsJsonAsync("/api/me/username", new
        {
            currentPassword = "wrong-password",
            newUsername = "newname"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using var other = factory.CreateClient();
        var signup = await other.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "taken.name",
            password = "Other1!x"
        });
        signup.EnsureSuccessStatusCode();

        var duplicate = await client.PostAsJsonAsync("/api/me/username", new
        {
            currentPassword = ApiFactory.TestPassword,
            newUsername = "TAKEN.NAME"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task UsernameChange_SignsOutOtherBrowsers()
    {
        using var factory = new ApiFactory();
        using var thisDevice = await factory.CreateSignedInClientAsync();
        using var otherDevice = await factory.CreateSignedInClientAsync();

        var changed = await thisDevice.PostAsJsonAsync("/api/me/username", new
        {
            currentPassword = ApiFactory.TestPassword,
            newUsername = "renamed.twice"
        });
        changed.EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await thisDevice.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task PasswordChange_RejectsABadCurrentPassword_AndWeakNewOnes()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var wrongCurrent = await client.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = "not-the-password",
            newPassword = "NewPassw0rd!"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongCurrent.StatusCode);

        var weak = await client.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = ApiFactory.TestPassword,
            newPassword = "password1"          // no symbol
        });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
    }

    [Fact]
    public async Task PasswordChange_SignsOutOtherDevices_AndKeepsThisOne()
    {
        using var factory = new ApiFactory();
        using var thisDevice = await factory.CreateSignedInClientAsync();

        using var otherDevice = factory.CreateClient();
        var otherLogin = await otherDevice.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        otherLogin.EnsureSuccessStatusCode();

        var changed = await thisDevice.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = ApiFactory.TestPassword,
            newPassword = "NewPassw0rd!"
        });
        changed.EnsureSuccessStatusCode();

        // The other cookie carries the old stamp and is now refused.
        var otherMe = await otherDevice.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, otherMe.StatusCode);

        // This browser was signed back in with the new stamp.
        var thisMe = await thisDevice.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, thisMe.StatusCode);

        using var fresh = factory.CreateClient();
        var oldLogin = await fresh.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        var newLogin = await fresh.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = "NewPassw0rd!"
        });
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
    }

    [Fact]
    public async Task DeleteAccount_RequiresThePassword_AndFreesTheUsername()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var wrong = await client.PostAsJsonAsync("/api/me/delete", new { password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var deleted = await client.PostAsJsonAsync("/api/me/delete", new
        {
            password = ApiFactory.TestPassword
        });
        deleted.EnsureSuccessStatusCode();

        var me = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);

        using var fresh = factory.CreateClient();
        var login = await fresh.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);

        // The username is cleared, so someone can sign up with it again.
        var signup = await fresh.PostAsJsonAsync("/api/auth/signup", new
        {
            username = ApiFactory.TestUsername,
            password = "Another1!"
        });
        signup.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Notifications_CanBeReadUnreadAndDeletedOneAtATime()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();

        var buy = await client.PostAsJsonAsync("/api/shop/buy", new { code = "HINT", packSize = 5 });
        buy.EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/notifications");
        var id = list.GetProperty("notifications")[0].GetProperty("id").GetInt32();
        Assert.Equal(1, list.GetProperty("unread").GetInt32());

        var read = await client.PostAsync($"/api/notifications/{id}/read", null);
        read.EnsureSuccessStatusCode();
        Assert.Equal(0, (await read.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("unread").GetInt32());

        var unread = await client.PostAsync($"/api/notifications/{id}/unread", null);
        unread.EnsureSuccessStatusCode();
        Assert.Equal(1, (await unread.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("unread").GetInt32());

        var deleted = await client.DeleteAsync($"/api/notifications/{id}");
        deleted.EnsureSuccessStatusCode();

        var empty = await client.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(0, empty.GetProperty("notifications").GetArrayLength());
        Assert.Equal(0, empty.GetProperty("unread").GetInt32());
    }

    [Fact]
    public async Task Notifications_BelongToTheirOwner()
    {
        using var factory = new ApiFactory();
        using var owner = await factory.CreateSignedInClientAsync();

        var buy = await owner.PostAsJsonAsync("/api/shop/buy", new { code = "HINT", packSize = 5 });
        buy.EnsureSuccessStatusCode();

        var list = await owner.GetFromJsonAsync<JsonElement>("/api/notifications");
        var id = list.GetProperty("notifications")[0].GetProperty("id").GetInt32();

        using var other = factory.CreateClient();
        var signup = await other.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "otherplayer",
            password = "Other1!x"
        });
        signup.EnsureSuccessStatusCode();

        var peek = await other.PostAsync($"/api/notifications/{id}/read", null);
        var remove = await other.DeleteAsync($"/api/notifications/{id}");

        Assert.Equal(HttpStatusCode.NotFound, peek.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
    }

    [Fact]
    public async Task PasswordPolicy_IsAvailableToTheSignupChecklist()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var policy = await client.GetFromJsonAsync<JsonElement>("/api/auth/password-policy");

        Assert.Equal(8, policy.GetProperty("minLength").GetInt32());
        Assert.True(policy.GetProperty("requireUppercase").GetBoolean());
        Assert.True(policy.GetProperty("requireLowercase").GetBoolean());
        Assert.True(policy.GetProperty("requireNumber").GetBoolean());
        Assert.True(policy.GetProperty("requireSymbol").GetBoolean());
        Assert.True(policy.GetProperty("rules").GetArrayLength() >= 5);
    }

    [Fact]
    public async Task Notifications_UnreadCount_IsNotCappedByTheListPage()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();
        await SeedUnreadNotificationsAsync(factory, 60);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/notifications");

        Assert.Equal(60, list.GetProperty("unread").GetInt32());
        Assert.Equal(50, list.GetProperty("notifications").GetArrayLength());
    }

    [Fact]
    public async Task RepairReminder_IsAddedOncePerAppDay()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();
        await PrepareRepairableStreakAsync(factory, StreakService.Today().AddDays(-2));

        (await client.GetAsync("/api/me")).EnsureSuccessStatusCode();
        (await client.GetAsync("/api/me")).EnsureSuccessStatusCode();

        Assert.Equal(1, await CountRepairRemindersAsync(factory));
    }

    [Fact]
    public async Task RepairReminder_FromAnEarlierDay_DoesNotBlockTodaysReminder()
    {
        using var factory = new ApiFactory();
        using var client = await factory.CreateSignedInClientAsync();
        await PrepareRepairableStreakAsync(factory, StreakService.Today().AddDays(-2));

        var todayStartUtc = StreakService.NextMidnightUtc(StreakService.Today().AddDays(-1));
        await AddRepairReminderAsync(factory, todayStartUtc.AddHours(-1));

        (await client.GetAsync("/api/me")).EnsureSuccessStatusCode();

        Assert.Equal(1, await CountRepairRemindersAsync(factory, todayStartUtc));
    }

    private static async Task SeedUnreadNotificationsAsync(ApiFactory factory, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);

        var start = DateTime.UtcNow.AddMinutes(-count);
        db.Notifications.AddRange(Enumerable.Range(0, count).Select(i => new Notification
        {
            UserId = user.Id,
            Message = "Queued " + i,
            Type = "general",
            IsRead = false,
            CreatedAt = start.AddMinutes(i)
        }));

        await db.SaveChangesAsync();
    }

    private static async Task PrepareRepairableStreakAsync(ApiFactory factory, DateOnly lastActivity)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);

        var item = await db.ShopItems.FirstOrDefaultAsync(s => s.Code == "STREAK_REPAIR");
        if (item == null)
        {
            item = new ShopItem
            {
                Code = "STREAK_REPAIR",
                Name = "Streak repair",
                Description = "Restores a broken streak",
                Price5Pack = 40,
                Price10Pack = 70
            };
            db.ShopItems.Add(item);
            await db.SaveChangesAsync();
        }

        var inventory = await db.UserInventory.FindAsync(user.Id, item.Id);
        if (inventory == null)
        {
            db.UserInventory.Add(new UserInventory
            {
                UserId = user.Id,
                ShopItemId = item.Id,
                Quantity = 1
            });
        }
        else
        {
            inventory.Quantity = Math.Max(1, inventory.Quantity);
        }

        user.CurrentStreak = 5;
        user.LongestStreak = 7;
        user.LastActivityDate = lastActivity;

        await db.SaveChangesAsync();
    }

    private static async Task AddRepairReminderAsync(ApiFactory factory, DateTime createdAt)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);

        db.Notifications.Add(new Notification
        {
            UserId = user.Id,
            Message = "Your streak was broken.",
            Type = "repair",
            IsRead = false,
            CreatedAt = createdAt
        });

        await db.SaveChangesAsync();
    }

    private static async Task<int> CountRepairRemindersAsync(ApiFactory factory, DateTime? since = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);

        var query = db.Notifications.Where(n => n.UserId == user.Id && n.Type == "repair");
        if (since != null) query = query.Where(n => n.CreatedAt >= since.Value);

        return await query.CountAsync();
    }
}
