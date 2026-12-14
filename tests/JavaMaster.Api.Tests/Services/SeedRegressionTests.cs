using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Tests.Services;

/// <summary>
/// Guards the seeding rules that keep an existing database intact: stable keys
/// for ranks and shop items, prompt-based adoption of legacy questions, and the
/// Final Test prompt clarification that must never overwrite a professor's edit.
/// </summary>
public class SeedRegressionTests
{
    private static AppDbContext NewDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("seed-regression-" + Guid.NewGuid())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task DbSeeder_TopsUpMissingRanksAndShopItems_AndKeepsExistingRows()
    {
        await using var db = NewDb();
        db.Ranks.Add(new Rank { Name = "Starter", MinXp = 0, MaxXp = 1234, IconFile = "custom.png" });
        db.ShopItems.Add(new ShopItem
        {
            Code = "HINT", Name = "Hints (custom)", Description = "Kept",
            Price5Pack = 99, Price10Pack = 199
        });
        await db.SaveChangesAsync();

        await DbSeeder.SeedAsync(db);

        var ranks = await db.Ranks.ToListAsync();
        Assert.Equal(8, ranks.Count);
        Assert.Contains(ranks, r => r.Name == "Legend");
        var starter = ranks.Single(r => r.Name == "Starter");
        Assert.Equal(1234, starter.MaxXp);
        Assert.Equal("custom.png", starter.IconFile);

        var items = await db.ShopItems.ToListAsync();
        Assert.Equal(3, items.Count);
        Assert.Contains(items, i => i.Code == "HEAL_POTION");
        Assert.Contains(items, i => i.Code == "STREAK_REPAIR");
        var hint = items.Single(i => i.Code == "HINT");
        Assert.Equal(99, hint.Price5Pack);
        Assert.Equal("Hints (custom)", hint.Name);
    }

    [Fact]
    public async Task DbSeeder_IsIdempotent()
    {
        await using var db = NewDb();
        await DbSeeder.SeedAsync(db);
        await DbSeeder.SeedAsync(db);

        Assert.Equal(8, await db.Ranks.CountAsync());
        Assert.Equal(3, await db.ShopItems.CountAsync());
        Assert.Equal(5, await db.Questions.CountAsync(q => q.Purpose == QuestionPurpose.Daily));
        Assert.Equal(2, await db.LearnSections.CountAsync());
        Assert.Equal(7, await db.LearnNodes.CountAsync());
    }

    [Fact]
    public async Task LessonContent_AdoptsLegacyQuestionsByPromptNotPosition()
    {
        await using var db = NewDb();
        var lesson = LessonContent.Lessons[0];
        var first = lesson.Questions[0];
        var second = lesson.Questions[1];

        var section = new LearnSection { Title = "Introduction to Java", SortOrder = 1 };
        var node = new LearnNode { Title = "Hello World", NodeType = NodeType.Lesson, SortOrder = 1 };
        section.Nodes.Add(node);
        db.LearnSections.Add(section);
        await db.SaveChangesAsync();

        var q1 = new Question { Prompt = first.Prompt, Type = first.Type, Purpose = QuestionPurpose.Lesson };
        var q2 = new Question { Prompt = second.Prompt, Type = second.Type, Purpose = QuestionPurpose.Lesson };
        db.Questions.AddRange(q1, q2);
        await db.SaveChangesAsync();
        var q1Id = q1.Id;

        // Deliberately reversed: a positional match would swap the two codes.
        db.NodeQuestions.AddRange(
            new NodeQuestion { LearnNodeId = node.Id, QuestionId = q2.Id, SortOrder = 1 },
            new NodeQuestion { LearnNodeId = node.Id, QuestionId = q1.Id, SortOrder = 2 });
        await db.SaveChangesAsync();

        await LessonContent.SeedAsync(db);

        var adopted1 = await db.Questions.SingleAsync(q => q.Prompt == first.Prompt);
        var adopted2 = await db.Questions.SingleAsync(q => q.Prompt == second.Prompt);
        Assert.Equal(first.Code, adopted1.Code);
        Assert.Equal(second.Code, adopted2.Code);
        Assert.Equal(q1Id, adopted1.Id);
        Assert.Equal(5, await db.NodeQuestions.CountAsync(nq => nq.LearnNodeId == node.Id));
    }

    [Fact]
    public async Task LessonContent_DoesNotAdoptARewrittenLegacyQuestion()
    {
        await using var db = NewDb();
        var section = new LearnSection { Title = "Introduction to Java", SortOrder = 1 };
        var node = new LearnNode { Title = "Hello World", NodeType = NodeType.Lesson, SortOrder = 1 };
        section.Nodes.Add(node);
        db.LearnSections.Add(section);
        await db.SaveChangesAsync();

        var rewritten = new Question
        {
            Prompt = "A warm-up the professor rewrote.",
            Type = QuestionType.MultipleChoice,
            Purpose = QuestionPurpose.Lesson
        };
        db.Questions.Add(rewritten);
        await db.SaveChangesAsync();
        db.NodeQuestions.Add(new NodeQuestion
        {
            LearnNodeId = node.Id, QuestionId = rewritten.Id, SortOrder = 1
        });
        await db.SaveChangesAsync();

        await LessonContent.SeedAsync(db);

        Assert.Null((await db.Questions.SingleAsync(q => q.Id == rewritten.Id)).Code);
        Assert.NotNull(await db.Questions.SingleOrDefaultAsync(q => q.Code == "hello-world.q1"));
    }

    [Fact]
    public async Task TestContent_SeedsClarifiedPromptAndKeepsProfessorEdits()
    {
        await using var db = NewDb();
        await AddTestNodeAsync(db);

        await TestContent.SeedAsync(db);

        var question = await db.Questions.SingleAsync(q => q.Code == TestContent.QuestionCode);
        Assert.Equal(TestContent.ProjectPrompt, question.Prompt);
        Assert.Contains("unitsEnrolled", question.Prompt);

        question.Prompt = "Professor wording";
        await db.SaveChangesAsync();
        await TestContent.SeedAsync(db);

        Assert.Equal("Professor wording",
            (await db.Questions.SingleAsync(q => q.Code == TestContent.QuestionCode)).Prompt);
    }

    [Fact]
    public async Task TestContent_UpgradesOnlyTheOldSeededPrompt()
    {
        await using var db = NewDb();
        await AddTestNodeAsync(db);
        db.Questions.Add(new Question
        {
            Code = TestContent.QuestionCode,
            Type = QuestionType.Project,
            Purpose = QuestionPurpose.Lesson,
            Prompt = TestContent.LegacyPrompt
        });
        await db.SaveChangesAsync();

        await TestContent.SeedAsync(db);

        Assert.Equal(TestContent.ProjectPrompt,
            (await db.Questions.SingleAsync(q => q.Code == TestContent.QuestionCode)).Prompt);
    }

    private static async Task AddTestNodeAsync(AppDbContext db)
    {
        var section = new LearnSection { Title = "Test section", SortOrder = 1 };
        section.Nodes.Add(new LearnNode { Title = "Test", NodeType = NodeType.Test, SortOrder = 7 });
        db.LearnSections.Add(section);
        await db.SaveChangesAsync();
    }
}
