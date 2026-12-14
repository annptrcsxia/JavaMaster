using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace JavaMaster.Api.Tests.Integration;

public class DecksApiTests : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly ApiFactory _factory;
    private HttpClient _client = null!;

    public DecksApiTests(ApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.SeedAsync();
        _client = await _factory.CreateSignedInClientAsync();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ShopPurchase_CreatesAndClearsANotification()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var client = await factory.CreateSignedInClientAsync();

        var buy = await client.PostAsJsonAsync("/api/shop/buy", new { code = "HINT", packSize = 5 });
        buy.EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(1, list.GetProperty("unread").GetInt32());

        var notifications = list.GetProperty("notifications");
        Assert.Equal(1, notifications.GetArrayLength());
        Assert.Contains("bought", notifications[0].GetProperty("message").GetString());

        var read = await client.PostAsync("/api/notifications/read", null);
        read.EnsureSuccessStatusCode();

        var afterRead = await client.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(0, afterRead.GetProperty("unread").GetInt32());

        var clear = await client.DeleteAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
    }

    [Fact]
    public async Task CreateDeck_RejectsDuplicateOptions()
    {
        var response = await _client.PostAsJsonAsync("/api/decks", new
        {
            name = "Invalid deck",
            cover = 1,
            share = "private",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "A", "B", "C" },
                    correct = 0
                }
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("different", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task CreateDeck_StoresValidatedCards()
    {
        var response = await _client.PostAsJsonAsync("/api/decks", new
        {
            name = "Valid deck",
            cover = 2,
            share = "private",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("items").GetInt32());
        Assert.Equal(1, body.GetProperty("cards").GetArrayLength());
        Assert.Equal(1, body.GetProperty("cards")[0].GetProperty("correct").GetInt32());
    }

    [Fact]
    public async Task CreateDeck_RejectsANameLongerThan30Characters()
    {
        var response = await _client.PostAsJsonAsync("/api/decks", new
        {
            name = new string('A', 31),
            cover = 1,
            share = "private",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("30", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task CreateDeck_RejectsMoreThan35Cards()
    {
        var cards = Enumerable.Range(0, 36).Select(i => new
        {
            id = i + 1,
            type = "multiple-choice",
            question = "Question " + i,
            options = new[] { "A", "B", "C", "D" },
            correct = 1
        }).ToArray();

        var response = await _client.PostAsJsonAsync("/api/decks", new
        {
            name = "Too many cards",
            cover = 1,
            share = "private",
            cards
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("35", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task SharedDeckCode_FindsAPublicDeck()
    {
        var found = await _client.GetFromJsonAsync<JsonElement>("/api/decks/code/PUB001");

        Assert.Equal(_factory.PublicDeckId, found.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task SharedDeckCode_DoesNotFindAPrivateDeck()
    {
        var response = await _client.GetAsync("/api/decks/code/PRIV01");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SharedDeckCode_RejectsABrowserWhoseCookieWasInvalidated()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var first = await factory.CreateSignedInClientAsync();

        using var second = factory.CreateClient();
        var login = await second.PostAsJsonAsync("/api/auth/login", new
        {
            username = ApiFactory.TestUsername,
            password = ApiFactory.TestPassword
        });
        login.EnsureSuccessStatusCode();

        var changed = await first.PostAsJsonAsync("/api/me/password", new
        {
            currentPassword = ApiFactory.TestPassword,
            newPassword = "NewPassw0rd!"
        });
        changed.EnsureSuccessStatusCode();

        var code = await second.GetAsync("/api/decks/code/PUB001");

        Assert.Equal(HttpStatusCode.Unauthorized, code.StatusCode);
    }

    [Fact]
    public async Task DeckMutations_RejectAnotherPlayer()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();
        using var owner = await factory.CreateSignedInClientAsync();

        var created = await owner.PostAsJsonAsync("/api/decks", new
        {
            name = "Guarded deck",
            cover = 1,
            share = "private",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });
        created.EnsureSuccessStatusCode();
        var deckId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        using var other = factory.CreateClient();
        var signup = await other.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "deckintruder",
            password = "Other1!x"
        });
        signup.EnsureSuccessStatusCode();

        var patch = await other.PatchAsJsonAsync($"/api/decks/{deckId}", new
        {
            name = "Hijacked deck"
        });
        var archive = await other.PatchAsJsonAsync(
            $"/api/decks/{deckId}/archive", new { archived = true });
        var delete = await other.DeleteAsync($"/api/decks/{deckId}");

        Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, archive.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);

        var row = await owner.GetFromJsonAsync<JsonElement>($"/api/decks/{deckId}");
        Assert.Equal("Guarded deck", row.GetProperty("name").GetString());
        Assert.False(row.GetProperty("isArchived").GetBoolean());
    }

    [Fact]
    public async Task PrivateDeck_IsHiddenFromAnotherPlayer()
    {
        var get = await _client.GetAsync($"/api/decks/{_factory.PrivateDeckId}");
        var study = await _client.GetAsync($"/api/decks/{_factory.PrivateDeckId}/study");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, study.StatusCode);
    }

    [Fact]
    public async Task Study_DoesNotSendAnswerKeys()
    {
        var response = await _client.GetAsync($"/api/decks/{_factory.PublicDeckId}/study");
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("\"correct\"", json);
        Assert.DoesNotContain("\"answers\"", json);
        Assert.DoesNotContain("\"answer\"", json);
    }

    [Fact]
    public async Task Check_IsGradedByTheServer()
    {
        var study = await StartStudyAsync();

        var correct = await CheckAsync(study.SessionId, selected: 1);
        var wrong = await CheckAsync(study.SessionId, selected: 0);

        Assert.True(correct);
        Assert.False(wrong);
    }

    [Fact]
    public async Task Hint_NamesAWrongOption()
    {
        var study = await StartStudyAsync();

        var response = await _client.PostAsJsonAsync($"/api/decks/{_factory.PublicDeckId}/hint", new
        {
            sessionId = study.SessionId,
            cardIndex = 0,
            exclude = Array.Empty<int>()
        });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var index = body.GetProperty("index").GetInt32();

        Assert.NotEqual(1, index);   // 1 is the correct option
        Assert.True(body.GetProperty("quantity").GetInt32() < 10);   // one hint was spent
    }

    [Fact]
    public async Task Leaderboard_ShowsTheBestPassedRun_WithRankAndIcon()
    {
        var study = await StartStudyAsync();
        Assert.True(await CheckAsync(study.SessionId, selected: 1));

        var complete = await _client.PostAsJsonAsync(
            $"/api/decks/{_factory.PublicDeckId}/complete",
            new { sessionId = study.SessionId });
        complete.EnsureSuccessStatusCode();

        var board = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/decks/{_factory.PublicDeckId}/leaderboard");

        var entries = board.GetProperty("entries");
        Assert.True(entries.GetArrayLength() >= 1);

        var me = entries.EnumerateArray().First(e => e.GetProperty("isYou").GetBoolean());
        Assert.Equal(100, me.GetProperty("accuracy").GetInt32());
        Assert.False(string.IsNullOrEmpty(me.GetProperty("rankName").GetString()));
        Assert.StartsWith("/rank titles/", me.GetProperty("rankIcon").GetString());
    }

    [Fact]
    public async Task Archive_HidesTheDeck_UntilItIsRestored()
    {
        var created = await _client.PostAsJsonAsync("/api/decks", new
        {
            name = "Archive me",
            cover = 1,
            share = "public",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });
        created.EnsureSuccessStatusCode();
        var deckId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        // A non-archived deck cannot be deleted permanently.
        var earlyDelete = await _client.DeleteAsync($"/api/decks/{deckId}");
        Assert.Equal(HttpStatusCode.BadRequest, earlyDelete.StatusCode);

        var archived = await _client.PatchAsJsonAsync(
            $"/api/decks/{deckId}/archive", new { archived = true });
        archived.EnsureSuccessStatusCode();

        var list = await _client.GetFromJsonAsync<JsonElement>("/api/decks");
        var row = list.EnumerateArray().First(d => d.GetProperty("id").GetInt32() == deckId);
        Assert.True(row.GetProperty("isArchived").GetBoolean());

        using var other = _factory.CreateClient();
        var signup = await other.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "archivesnoop",
            password = "Other1!x"
        });
        signup.EnsureSuccessStatusCode();
        var hidden = await other.GetAsync($"/api/decks/{deckId}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        var restored = await _client.PatchAsJsonAsync(
            $"/api/decks/{deckId}/archive", new { archived = false });
        restored.EnsureSuccessStatusCode();

        var restoreDelete = await _client.DeleteAsync($"/api/decks/{deckId}");
        Assert.Equal(HttpStatusCode.BadRequest, restoreDelete.StatusCode);

        await _client.PatchAsJsonAsync($"/api/decks/{deckId}/archive", new { archived = true });
        var deleted = await _client.DeleteAsync($"/api/decks/{deckId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task StaleStudySession_Returns409_OnEveryStudyAction()
    {
        var deckId = await CreateFourOptionDeckAsync("Stale deck");
        var sessionId = await StartStudySessionAsync(deckId);
        var hintsBefore = await HintQuantityAsync();

        var updated = await _client.PatchAsJsonAsync($"/api/decks/{deckId}", new
        {
            name = "Stale deck edited",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one after the edit",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });
        updated.EnsureSuccessStatusCode();

        var check = await _client.PostAsJsonAsync($"/api/decks/{deckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected = 1 }
        });
        var reveal = await _client.PostAsJsonAsync($"/api/decks/{deckId}/reveal", new
        {
            sessionId,
            cardIndex = 0
        });
        var hint = await _client.PostAsJsonAsync($"/api/decks/{deckId}/hint", new
        {
            sessionId,
            cardIndex = 0,
            exclude = Array.Empty<int>()
        });
        var complete = await _client.PostAsJsonAsync(
            $"/api/decks/{deckId}/complete", new { sessionId });

        await AssertStudyConflictAsync(check);
        await AssertStudyConflictAsync(reveal);
        await AssertStudyConflictAsync(hint);
        await AssertStudyConflictAsync(complete);
        Assert.Equal(hintsBefore, await HintQuantityAsync());
    }

    [Fact]
    public async Task Hint_StopsAtThePerCardLimit_AndDoesNotSpendAnotherOne()
    {
        var deckId = await CreateFourOptionDeckAsync("Hint cap deck");

        var start = await _client.GetAsync($"/api/decks/{deckId}/study");
        start.EnsureSuccessStatusCode();
        var study = await start.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = study.GetProperty("sessionId").GetGuid();
        var cap = study.GetProperty("rules").GetProperty("maxHintsPerQuestion").GetInt32();
        Assert.Equal(2, cap);

        var hintsBefore = await HintQuantityAsync();
        var exclude = new List<int>();

        for (var i = 0; i < cap; i++)
        {
            var allowed = await _client.PostAsJsonAsync($"/api/decks/{deckId}/hint", new
            {
                sessionId,
                cardIndex = 0,
                exclude = exclude.ToArray()
            });
            allowed.EnsureSuccessStatusCode();

            var body = await allowed.Content.ReadFromJsonAsync<JsonElement>();
            var index = body.GetProperty("index").GetInt32();
            Assert.Contains(index, new[] { 0, 2, 3 });   // 1 is the correct option
            Assert.DoesNotContain(index, exclude);
            exclude.Add(index);
        }

        Assert.Equal(hintsBefore - cap, await HintQuantityAsync());

        var rejected = await _client.PostAsJsonAsync($"/api/decks/{deckId}/hint", new
        {
            sessionId,
            cardIndex = 0,
            exclude = exclude.ToArray()
        });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var rejectedBody = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("You have used all your hints for this card.",
            rejectedBody.GetProperty("error").GetString());
        Assert.Equal(hintsBefore - cap, await HintQuantityAsync());
    }

    [Fact]
    public async Task StudyActions_RejectAnotherPlayersSession()
    {
        var deckId = await CreateFourOptionDeckAsync("Session owner deck");
        var sessionId = await StartStudySessionAsync(deckId);

        using var other = _factory.CreateClient();
        var signup = await other.PostAsJsonAsync("/api/auth/signup", new
        {
            username = "sessionpeeker",
            password = "Other1!x"
        });
        signup.EnsureSuccessStatusCode();

        var ownerHintsBefore = await HintQuantityAsync();

        var check = await other.PostAsJsonAsync($"/api/decks/{deckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected = 1 }
        });
        var reveal = await other.PostAsJsonAsync($"/api/decks/{deckId}/reveal", new
        {
            sessionId,
            cardIndex = 0
        });
        var hint = await other.PostAsJsonAsync($"/api/decks/{deckId}/hint", new
        {
            sessionId,
            cardIndex = 0,
            exclude = Array.Empty<int>()
        });
        var complete = await other.PostAsJsonAsync(
            $"/api/decks/{deckId}/complete", new { sessionId });

        await AssertStudyRejectedAsync(check, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(reveal, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(hint, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(complete, HttpStatusCode.NotFound);
        Assert.Equal(ownerHintsBefore, await HintQuantityAsync());

        var mine = await _client.PostAsJsonAsync($"/api/decks/{deckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected = 1 }
        });
        mine.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task StudyActions_RejectASessionFromAnotherDeck()
    {
        var deckId = await CreateFourOptionDeckAsync("Session deck");
        var otherDeckId = await CreateFourOptionDeckAsync("Different deck");
        var sessionId = await StartStudySessionAsync(deckId);

        var check = await _client.PostAsJsonAsync($"/api/decks/{otherDeckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected = 1 }
        });
        var reveal = await _client.PostAsJsonAsync($"/api/decks/{otherDeckId}/reveal", new
        {
            sessionId,
            cardIndex = 0
        });
        var hint = await _client.PostAsJsonAsync($"/api/decks/{otherDeckId}/hint", new
        {
            sessionId,
            cardIndex = 0,
            exclude = Array.Empty<int>()
        });
        var complete = await _client.PostAsJsonAsync(
            $"/api/decks/{otherDeckId}/complete", new { sessionId });

        await AssertStudyRejectedAsync(check, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(reveal, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(hint, HttpStatusCode.BadRequest);
        await AssertStudyRejectedAsync(complete, HttpStatusCode.NotFound);

        var correctDeck = await _client.PostAsJsonAsync($"/api/decks/{deckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected = 1 }
        });
        correctDeck.EnsureSuccessStatusCode();
    }

    private async Task<int> CreateFourOptionDeckAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/api/decks", new
        {
            name,
            cover = 1,
            share = "private",
            cards = new[]
            {
                new
                {
                    id = 1,
                    type = "multiple-choice",
                    question = "Pick one",
                    options = new[] { "A", "B", "C", "D" },
                    correct = 1
                }
            }
        });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetInt32();
    }

    private async Task<Guid> StartStudySessionAsync(int deckId)
    {
        var response = await _client.GetAsync($"/api/decks/{deckId}/study");
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("sessionId").GetGuid();
    }

    private async Task<int> HintQuantityAsync() => await HintQuantityForAsync(_client);

    private static async Task<int> HintQuantityForAsync(HttpClient client)
    {
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        var inventory = me.GetProperty("inventory");
        return inventory.TryGetProperty("HINT", out var hint) ? hint.GetInt32() : 0;
    }

    private static async Task AssertStudyConflictAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("This deck was updated. Please restart your study session.",
            body.GetProperty("error").GetString());
    }

    private static async Task AssertStudyRejectedAsync(
        HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));
    }

    private async Task<(Guid SessionId, JsonElement Body)> StartStudyAsync()
    {
        var response = await _client.GetAsync($"/api/decks/{_factory.PublicDeckId}/study");
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("sessionId").GetGuid(), body);
    }

    private async Task<bool> CheckAsync(Guid sessionId, int selected)
    {
        var response = await _client.PostAsJsonAsync($"/api/decks/{_factory.PublicDeckId}/check", new
        {
            sessionId,
            cardIndex = 0,
            answer = new { selected }
        });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("correct").GetBoolean();
    }
}
