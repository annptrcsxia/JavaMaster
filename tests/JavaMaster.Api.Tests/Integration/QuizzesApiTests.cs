using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JavaMaster.Api.Tests.Integration;

public class QuizzesApiTests
{
    [Fact]
    public async Task Student_CannotUseTheTeacherQuizApi()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var list = await client.GetAsync("/api/quizzes");
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        var create = await client.PostAsJsonAsync("/api/quizzes", new
        {
            name = "Should not save",
            share = "public",
            cover = 1,
            cards = new[] { Card() }
        });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Teacher_CanCreateAndReadBackAQuiz()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        await PromoteAsync(factory);
        using var client = await factory.CreateSignedInClientAsync();

        var create = await client.PostAsJsonAsync("/api/quizzes", new
        {
            name = "Variables check",
            share = "public",
            cover = 2,
            cards = new[] { Card() }
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal("Variables check", created.GetProperty("name").GetString());
        Assert.Equal(1, created.GetProperty("items").GetInt32());
        Assert.Equal(6, created.GetProperty("code").GetString()!.Length);

        var read = await client.GetFromJsonAsync<JsonElement>("/api/quizzes/" + id);
        Assert.Equal("Variables check", read.GetProperty("name").GetString());
        Assert.Equal(1, read.GetProperty("cards").GetArrayLength());

        var list = await client.GetFromJsonAsync<JsonElement>("/api/quizzes");
        Assert.Equal(1, list.GetArrayLength());
    }

    [Fact]
    public async Task CreatedQuiz_CodeIsSixNumericDigits()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        await PromoteAsync(factory);
        using var client = await factory.CreateSignedInClientAsync();

        var codes = new HashSet<string>();
        for (var i = 0; i < 3; i++)
        {
            var create = await client.PostAsJsonAsync("/api/quizzes", new
            {
                name = "Code check " + i,
                share = "public",
                cover = 1,
                cards = new[] { Card() }
            });
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);

            var created = await create.Content.ReadFromJsonAsync<JsonElement>();
            var code = created.GetProperty("code").GetString()!;
            Assert.Matches("^[1-9][0-9]{5}$", code);
            Assert.True(codes.Add(code));
        }
    }

    [Fact]
    public async Task Teacher_CannotSeeOrChangeAnotherTeachersQuiz()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        await PromoteAsync(factory);

        using var owner = await factory.CreateSignedInClientAsync();
        var create = await owner.PostAsJsonAsync("/api/quizzes", new
        {
            name = "Owner quiz",
            share = "public",
            cover = 1,
            cards = new[] { Card() }
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        using var other = await CreateTeacherClientAsync(factory, "otherprof", UserRole.Professor);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/quizzes/" + id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync("/api/quizzes/" + id, new
        {
            name = "Taken over",
            share = "public",
            cover = 1,
            cards = new[] { Card() }
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/quizzes/" + id + "/schedule", new
        {
            scheduledAt = DateTime.UtcNow.AddHours(1)
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync("/api/quizzes/" + id + "/status", new
        {
            status = "live"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PatchAsJsonAsync("/api/quizzes/" + id + "/archive", new
        {
            archived = true
        })).StatusCode);

        var list = await other.GetFromJsonAsync<JsonElement>("/api/quizzes");
        Assert.Equal(0, list.GetArrayLength());

        var read = await owner.GetFromJsonAsync<JsonElement>("/api/quizzes/" + id);
        Assert.Equal("Owner quiz", read.GetProperty("name").GetString());
        Assert.Equal("dr", read.GetProperty("status").GetString());
    }

    // Admin is a teacher role, but quizzes stay owner-scoped: an Admin cannot
    // reach a Professor's quiz.
    [Fact]
    public async Task Admin_CanManageOwnQuizzesOnly()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        await PromoteAsync(factory);

        using var professor = await factory.CreateSignedInClientAsync();
        var create = await professor.PostAsJsonAsync("/api/quizzes", new
        {
            name = "Professor quiz",
            share = "public",
            cover = 1,
            cards = new[] { Card() }
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var professorId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        using var admin = await CreateTeacherClientAsync(factory, "testadmin", UserRole.Admin);

        var own = await admin.PostAsJsonAsync("/api/quizzes", new
        {
            name = "Admin quiz",
            share = "private",
            cover = 3,
            cards = new[] { Card() }
        });
        Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        var ownId = (await own.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var read = await admin.GetFromJsonAsync<JsonElement>("/api/quizzes/" + ownId);
        Assert.Equal("Admin quiz", read.GetProperty("name").GetString());

        var list = await admin.GetFromJsonAsync<JsonElement>("/api/quizzes");
        Assert.Equal(1, list.GetArrayLength());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/quizzes/" + professorId)).StatusCode);
    }

    private static object Card() => new
    {
        type = "multiple-choice",
        question = "Which type holds a whole number?",
        options = new[] { "int", "double", "String", "boolean" },
        correct = 0,
        timer = 30
    };

    private static async Task PromoteAsync(ApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);
        user.Role = UserRole.Professor;
        await db.SaveChangesAsync();
    }

    // Adds a second account with the given role and signs it in, so isolation
    // between two teachers can be exercised end to end.
    private static async Task<HttpClient> CreateTeacherClientAsync(
        ApiFactory factory, string username, UserRole role)
    {
        const string password = "Teacher1234!";

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = new User
            {
                Username = username,
                MicrosoftObjectId = "test-" + username,
                Email = username + "@example.com",
                FullName = username,
                Role = role
            };
            user.PasswordHash = new PasswordHasher<User>().HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { username, password });
        login.EnsureSuccessStatusCode();
        return client;
    }
}
