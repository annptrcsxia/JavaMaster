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

public class DailyShopStreakTests
{
    // Runs a change against the test database in its own scope, the same way
    // the seeded factory does, so the request pipeline sees the result.
    private static async Task WithDbAsync(ApiFactory factory, Func<AppDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await action(db);
    }

    [Fact]
    public async Task Daily_AnsweringCorrectly_PaysOnce_AndLocksTheDay()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();

        await WithDbAsync(factory, async db =>
        {
            // Keep the rotation to exactly one question so the test always
            // grades the row it seeded, even if the shared factory later learns
            // to seed daily content of its own.
            db.Questions.RemoveRange(db.Questions.Where(q => q.Purpose == QuestionPurpose.Daily));
            await db.SaveChangesAsync();

            db.Questions.Add(new Question
            {
                Code = "test.daily",
                Type = QuestionType.MultipleChoice,
                Purpose = QuestionPurpose.Daily,
                Prompt = "Pick one.",
                Payload = "{\"options\":[{\"id\":\"a\",\"text\":\"A\"},{\"id\":\"b\",\"text\":\"B\"}]}",
                AnswerKey = "{\"correctOptionId\":\"b\",\"correctMessage\":\"Nice work!\"}",
                IsActive = true
            });
            await db.SaveChangesAsync();
        });

        using var client = await factory.CreateSignedInClientAsync();

        var before = await client.GetFromJsonAsync<JsonElement>("/api/daily");
        Assert.False(before.GetProperty("completed").GetBoolean());
        Assert.False(before.GetProperty("question").TryGetProperty("answerKey", out _));

        var wrong = await client.PostAsJsonAsync("/api/daily/answer", new { answer = new { optionId = "a" } });
        wrong.EnsureSuccessStatusCode();
        var wrongBody = await wrong.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(wrongBody.GetProperty("correct").GetBoolean());

        var answer = await client.PostAsJsonAsync("/api/daily/answer", new { answer = new { optionId = "b" } });
        answer.EnsureSuccessStatusCode();
        var body = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("correct").GetBoolean());
        Assert.Equal("Nice work!", body.GetProperty("message").GetString());

        var reward = body.GetProperty("reward");
        Assert.Equal(GameRules.DailyXp, reward.GetProperty("xpEarned").GetInt32());
        Assert.Equal(GameRules.DailyCoins, reward.GetProperty("coinsEarned").GetInt32());
        Assert.Equal(1, reward.GetProperty("streak").GetInt32());
        // 80 seeded coins, plus the daily reward, plus the first-day streak bonus.
        Assert.Equal(80 + GameRules.DailyCoins + GameRules.StreakBonusCoins,
            reward.GetProperty("coinsTotal").GetInt32());

        var after = await client.GetFromJsonAsync<JsonElement>("/api/daily");
        Assert.True(after.GetProperty("completed").GetBoolean());

        var second = await client.PostAsJsonAsync("/api/daily/answer", new { answer = new { optionId = "b" } });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Streak_Repair_ConsumesOneItem_AndCoversTheMissedDay()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();

        await WithDbAsync(factory, async db =>
        {
            var item = new ShopItem
            {
                Code = "STREAK_REPAIR",
                Name = "Streak repairs",
                Description = "Test repair",
                Price5Pack = 150,
                Price10Pack = 275
            };
            db.ShopItems.Add(item);
            await db.SaveChangesAsync();

            var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);
            db.UserInventory.Add(new UserInventory { UserId = user.Id, ShopItemId = item.Id, Quantity = 1 });
            user.CurrentStreak = 4;
            user.LongestStreak = 4;
            user.LastActivityDate = StreakService.Today().AddDays(-2);
            await db.SaveChangesAsync();
        });

        using var client = await factory.CreateSignedInClientAsync();

        var repair = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/streak/repair"));
        repair.EnsureSuccessStatusCode();
        var body = await repair.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, body.GetProperty("streak").GetInt32());
        Assert.Equal(0, body.GetProperty("repairsLeft").GetInt32());

        await WithDbAsync(factory, async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);
            Assert.Equal(StreakService.Today().AddDays(-1), user.LastActivityDate);
        });
    }

    [Fact]
    public async Task Streak_Repair_WithoutTheShopItem_FailsSafely()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();

        // The factory seeds no STREAK_REPAIR row. A player in the repair window
        // must get a clear error, not a 500 and not a half-applied repair.
        var missedDay = StreakService.Today().AddDays(-2);
        await WithDbAsync(factory, async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);
            user.CurrentStreak = 4;
            user.LastActivityDate = missedDay;
            await db.SaveChangesAsync();
        });

        using var client = await factory.CreateSignedInClientAsync();

        var repair = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/streak/repair"));
        Assert.Equal(HttpStatusCode.BadRequest, repair.StatusCode);

        var body = await repair.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("error").GetString()));

        await WithDbAsync(factory, async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Username == ApiFactory.TestUsername);
            Assert.Equal(missedDay, user.LastActivityDate);
        });
    }

    [Fact]
    public async Task Shop_Buy_WithANegativePrice_IsRejected_AndChargesNothing()
    {
        using var factory = new ApiFactory();
        await factory.SeedAsync();

        await WithDbAsync(factory, async db =>
        {
            var hint = await db.ShopItems.SingleAsync(s => s.Code == "HINT");
            hint.Price5Pack = -30;
            hint.Price10Pack = -55;
            await db.SaveChangesAsync();
        });

        using var client = await factory.CreateSignedInClientAsync();

        var buy = await client.PostAsJsonAsync("/api/shop/buy", new { code = "HINT", packSize = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, buy.StatusCode);

        var shop = await client.GetFromJsonAsync<JsonElement>("/api/shop");
        Assert.Equal(80, shop.GetProperty("coins").GetInt32());
        var hintRow = shop.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("code").GetString() == "HINT");
        Assert.Equal(10, hintRow.GetProperty("owned").GetInt32());
    }
}
