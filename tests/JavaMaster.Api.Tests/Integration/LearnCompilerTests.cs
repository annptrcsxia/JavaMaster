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

public class LearnCompilerTests
{
    [Fact]
    public async Task Practice_WrongAnswer_FallsBackToTheExplanation_WhenCompilerIsOff()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.PracticeQuestionId}/check", new
            {
                nodeId = factory.PracticeNodeId,
                answer = new
                {
                    text = "wrong",
                    code = "class Main { public static void main(String[] args) { } }"
                }
            });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.False(body.GetProperty("correct").GetBoolean());
        Assert.Equal("The practice explanation.", body.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task Practice_WhenCompilerIsEnabledButJdkIsMissing_ReturnsAFriendlyError()
    {
        using var factory = new ApiFactory(compilerEnabled: true, javaBinPath: "Z:\\missing-jdk");
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.PracticeQuestionId}/check", new
            {
                nodeId = factory.PracticeNodeId,
                answer = new
                {
                    text = "wrong",
                    code = "class Main { public static void main(String[] args) { } }"
                }
            });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("correct").GetBoolean());
        Assert.Contains("not installed", body.GetProperty("error").GetString());
        Assert.Contains("Ask your teacher", body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task FinalTest_WhenCompilerIsDisabled_ReturnsAClearMessage()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.ProjectQuestionId}/check", new
            {
                nodeId = factory.ProjectNodeId,
                answer = new { code = "class Main { }" }
            });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("turned off for this demo", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FinalTest_WhenCompilerIsEnabledButJdkIsMissing_ReturnsAClearMessage()
    {
        using var factory = new ApiFactory(compilerEnabled: true, javaBinPath: "Z:\\missing-jdk");
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.ProjectQuestionId}/check", new
            {
                nodeId = factory.ProjectNodeId,
                answer = new { code = "class Main { }" }
            });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("not installed", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FinalTest_WithoutCode_ReturnsABadRequest()
    {
        using var factory = new ApiFactory(compilerEnabled: true, javaBinPath: "Z:\\missing-jdk");
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.ProjectQuestionId}/check", new
            {
                nodeId = factory.ProjectNodeId,
                answer = new { code = "" }
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("Paste your project code", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FinalTest_WithCodeOverTheLimit_ReturnsABadRequest()
    {
        using var factory = new ApiFactory(compilerEnabled: true, javaBinPath: "Z:\\missing-jdk");
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.ProjectQuestionId}/check", new
            {
                nodeId = factory.ProjectNodeId,
                answer = new { code = new string('a', JavaRunnerService.MaxCodeChars + 1) }
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("longer than", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task FinalTest_WhenCompilerIsDisabled_ReportsThatBeforeCheckingTheCode()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.ProjectQuestionId}/check", new
            {
                nodeId = factory.ProjectNodeId,
                answer = new { code = "" }
            });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("turned off for this demo", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Practice_WithCodeOverTheLimit_SkipsTheCompilerAndKeepsTheExplanation()
    {
        using var factory = new ApiFactory(compilerEnabled: true, javaBinPath: "Z:\\missing-jdk");
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{factory.PracticeQuestionId}/check", new
            {
                nodeId = factory.PracticeNodeId,
                answer = new
                {
                    text = "wrong",
                    code = new string('a', JavaRunnerService.MaxCodeChars + 1)
                }
            });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("correct").GetBoolean());
        Assert.Equal("The practice explanation.", body.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("error").ValueKind);
    }

    [Fact]
    public async Task Check_WithAnInactiveQuestion_ReturnsABadRequest()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();

        int inactiveQuestionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var topic = await db.Topics.FirstAsync();
            var inactive = new Question
            {
                Code = "test.inactive",
                TopicId = topic.Id,
                Type = QuestionType.FillBlank,
                Prompt = "A question that is no longer part of the lesson.",
                Payload = "{}",
                AnswerKey = "{\"accepted\":[\"right\"]}",
                IsActive = false
            };
            db.Questions.Add(inactive);
            await db.SaveChangesAsync();

            db.NodeQuestions.Add(new NodeQuestion
            {
                LearnNodeId = factory.PracticeNodeId,
                QuestionId = inactive.Id,
                SortOrder = 2
            });
            await db.SaveChangesAsync();
            inactiveQuestionId = inactive.Id;
        }

        using var client = await factory.CreateSignedInClientAsync();
        var response = await client.PostAsJsonAsync(
            $"/api/learn/questions/{inactiveQuestionId}/check", new
            {
                nodeId = factory.PracticeNodeId,
                answer = new { text = "right" }
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("not part of this node", body.GetProperty("error").GetString());
    }
}
