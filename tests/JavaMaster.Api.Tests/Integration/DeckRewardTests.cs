using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JavaMaster.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JavaMaster.Api.Tests.Integration;

public class DeckRewardTests
{
    [Fact]
    public async Task Replay_TopsUpToTheFullReward_ThenStops()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var first = await RunAsync(client, factory.RewardDeckId, correct: 4);
        Assert.Equal("first-clear", first.GetProperty("reason").GetString());
        Assert.Equal(80, first.GetProperty("accuracy").GetInt32());
        Assert.Equal(90, first.GetProperty("xpEarned").GetInt32());
        Assert.Equal(22, first.GetProperty("coinsEarned").GetInt32());

        var topUp = await RunAsync(client, factory.RewardDeckId, correct: 5);
        Assert.Equal("top-up", topUp.GetProperty("reason").GetString());
        Assert.Equal(100, topUp.GetProperty("accuracy").GetInt32());
        Assert.Equal(30, topUp.GetProperty("xpEarned").GetInt32());
        Assert.Equal(8, topUp.GetProperty("coinsEarned").GetInt32());
        Assert.Equal(120, topUp.GetProperty("paidXp").GetInt32());
        Assert.Equal(30, topUp.GetProperty("paidCoins").GetInt32());

        var again = await RunAsync(client, factory.RewardDeckId, correct: 5);
        Assert.Equal("already-full", again.GetProperty("reason").GetString());
        Assert.Equal(0, again.GetProperty("xpEarned").GetInt32());
        Assert.Equal(0, again.GetProperty("coinsEarned").GetInt32());

        var lower = await RunAsync(client, factory.RewardDeckId, correct: 3);
        Assert.Equal("already-full", lower.GetProperty("reason").GetString());
        Assert.Equal(0, lower.GetProperty("xpEarned").GetInt32());
    }

    [Fact]
    public async Task ADeckWithOnlyOneQuestionType_PaysNothing()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var body = await RunAsync(client, factory.SimpleDeckId, correct: 5);

        Assert.Equal("too-simple", body.GetProperty("reason").GetString());
        Assert.True(body.GetProperty("tooSimple").GetBoolean());
        Assert.Equal(2, body.GetProperty("minTypesForReward").GetInt32());
        Assert.Equal(0, body.GetProperty("xpEarned").GetInt32());
        Assert.Equal(0, body.GetProperty("coinsEarned").GetInt32());
    }

    [Fact]
    public async Task CompletingTheSameSessionTwice_DoesNotPayTwice()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var start = await client.GetAsync($"/api/decks/{factory.RewardDeckId}/study");
        start.EnsureSuccessStatusCode();
        var study = await start.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = study.GetProperty("sessionId").GetGuid();

        for (var i = 0; i < 5; i++)
        {
            var check = await client.PostAsJsonAsync($"/api/decks/{factory.RewardDeckId}/check", new
            {
                sessionId,
                cardIndex = i,
                answer = new { selected = 1 }
            });
            check.EnsureSuccessStatusCode();
        }

        var first = await client.PostAsJsonAsync(
            $"/api/decks/{factory.RewardDeckId}/complete", new { sessionId });
        first.EnsureSuccessStatusCode();

        var second = await client.PostAsJsonAsync(
            $"/api/decks/{factory.RewardDeckId}/complete", new { sessionId });
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task ADeckWithFewerThanFiveCards_PaysNothing()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var body = await RunAsync(client, factory.PublicDeckId, correct: 1, total: 1);

        Assert.Equal("too-small", body.GetProperty("reason").GetString());
        Assert.True(body.GetProperty("tooSmall").GetBoolean());
        Assert.Equal(5, body.GetProperty("minCardsForReward").GetInt32());
        Assert.Equal(0, body.GetProperty("xpEarned").GetInt32());
        Assert.Equal(0, body.GetProperty("coinsEarned").GetInt32());
    }

    [Fact]
    public async Task StaleSession_DoesNotPayRewards()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var start = await client.GetAsync($"/api/decks/{factory.RewardDeckId}/study");
        start.EnsureSuccessStatusCode();
        var study = await start.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = study.GetProperty("sessionId").GetGuid();

        for (var i = 0; i < 5; i++)
        {
            var check = await client.PostAsJsonAsync($"/api/decks/{factory.RewardDeckId}/check", new
            {
                sessionId,
                cardIndex = i,
                answer = new { selected = 1 }
            });
            check.EnsureSuccessStatusCode();
        }

        await MarkDeckUpdatedAfterSessionAsync(factory, factory.RewardDeckId);

        var complete = await client.PostAsJsonAsync(
            $"/api/decks/{factory.RewardDeckId}/complete", new { sessionId });

        Assert.Equal(HttpStatusCode.Conflict, complete.StatusCode);
        var body = await complete.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("This deck was updated. Please restart your study session.",
            body.GetProperty("error").GetString());

        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(80, me.GetProperty("coins").GetInt32());
        Assert.Equal(0, me.GetProperty("totalXp").GetInt32());
    }

    private static async Task MarkDeckUpdatedAfterSessionAsync(ApiFactory factory, int deckId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deck = await db.Decks.SingleAsync(d => d.Id == deckId);
        deck.UpdatedAt = DateTime.UtcNow.AddMinutes(1);
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> RunAsync(
        HttpClient client, int deckId, int correct, int total = 5)
    {
        var start = await client.GetAsync($"/api/decks/{deckId}/study");
        start.EnsureSuccessStatusCode();
        var study = await start.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = study.GetProperty("sessionId").GetGuid();

        for (var i = 0; i < total; i++)
        {
            var check = await client.PostAsJsonAsync($"/api/decks/{deckId}/check", new
            {
                sessionId,
                cardIndex = i,
                answer = new { selected = i < correct ? 1 : 0 }
            });
            check.EnsureSuccessStatusCode();
        }

        var complete = await client.PostAsJsonAsync(
            $"/api/decks/{deckId}/complete", new { sessionId });
        complete.EnsureSuccessStatusCode();
        return await complete.Content.ReadFromJsonAsync<JsonElement>();
    }
}
