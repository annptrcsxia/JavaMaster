using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JavaMaster.Api.Tests.Integration;

public class AuthApiTests
{
    [Fact]
    public async Task Api_WithoutLogin_Returns401()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var me = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Signup_CreatesTheAccount_AndSignsThePlayerIn()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var signup = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "newlearner",
            password = "Passw0rd!"
        });
        signup.EnsureSuccessStatusCode();

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("newlearner", me.GetProperty("fullName").GetString());
        Assert.True(me.GetProperty("coins").GetInt32() > 0);
    }

    [Fact]
    public async Task Signup_RejectsADuplicateUsername_RegardlessOfCase()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var first = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "learner.one",
            password = "Passw0rd!"
        });
        first.EnsureSuccessStatusCode();

        var duplicate = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "LEARNER.ONE",
            password = "Passw0rd!"
        });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Login_WithTheWrongPassword_IsRejected_AndLocksTheUsername()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var signup = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "throttled",
            password = "Passw0rd!"
        });
        signup.EnsureSuccessStatusCode();
        await client.PostAsync("/api/auth/logout", null);

        for (var i = 0; i < 3; i++)
        {
            var bad = await client.PostAsJsonAsync("/api/auth/login", new
            {
                username = "throttled",
                password = "wrong-password"
            });
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }

        // Even the right password is refused while the lockout is active.
        var locked = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = "throttled",
            password = "Passw0rd!"
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
    }

    [Fact]
    public async Task Logout_EndsTheSession()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var before = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        var logout = await client.PostAsync("/api/auth/logout", null);
        logout.EnsureSuccessStatusCode();

        var after = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task Signup_RejectsWeakOrInvalidInput()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var shortPassword = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "validname",
            password = "short"
        });
        var badName = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "not allowed!",
            password = "Passw0rd!"
        });

        Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
    }

    // The browser only shows data.error, so the two failures must read the same.
    [Fact]
    public async Task Login_FailsTheSameWay_ForAnUnknownUsername_AndForAWrongPassword()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var unknown = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = "nobody.here",
            password = "Passw0rd!"
        });
        var wrong = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = "not-the-password"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(
            await unknown.Content.ReadAsStringAsync(),
            await wrong.Content.ReadAsStringAsync());
    }

    // An overlong password is an attack input, not a shortcut into the hasher.
    [Fact]
    public async Task Login_RejectsAnOverlongPassword_AndStillAcceptsTheRealOne()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var tooLong = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = new string('a', PasswordPolicy.MaxLength + 1)
        });
        Assert.Equal(HttpStatusCode.Unauthorized, tooLong.StatusCode);

        var real = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        real.EnsureSuccessStatusCode();
    }

    // Sign-up commits the account and its starting kit in one write, so a new
    // player can never end up without the items they were promised.
    [Fact]
    public async Task Signup_CommitsTheStartingKit_WithTheAccount()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = factory.CreateClient();

        var signup = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "kitcheck",
            password = "Passw0rd!"
        });
        signup.EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = await db.Users.SingleAsync(u => u.Username == "kitcheck");
        var kit = await db.UserInventory
            .Where(i => i.UserId == user.Id)
            .Include(i => i.ShopItem)
            .ToListAsync();

        // The test host stocks only HINT, so exactly that starting item is due.
        var hint = Assert.Single(kit);
        Assert.Equal("HINT", hint.ShopItem!.Code);
        Assert.Equal(3, hint.Quantity);
    }
}
