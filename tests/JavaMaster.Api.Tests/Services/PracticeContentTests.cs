using System.Text.Json;
using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using JavaMaster.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Tests.Services;

public class PracticeContentTests
{
    private static PracticeContent.Practice JavaBasics2 =>
        PracticeContent.Practices.Single(p => p.NodeOrder == 6);

    private static Question QuestionOf(PracticeContent.Q q) =>
        new()
        {
            Type = QuestionType.FillBlank,
            AnswerKey = JsonSerializer.Serialize(q.AnswerKey)
        };

    [Fact]
    public void JavaBasics2_IsSeededWithFiveQuestions()
    {
        Assert.Equal("Java Basics 2", JavaBasics2.NodeTitle);
        Assert.Equal(5, JavaBasics2.Questions.Length);
        Assert.All(JavaBasics2.Questions, q => Assert.StartsWith("java-basics-2-v2.", q.Code));
    }

    [Fact]
    public void JavaBasics2_EveryAcceptedAnswerIsGradedCorrect()
    {
        foreach (var q in JavaBasics2.Questions)
        {
            var question = QuestionOf(q);
            var key = JsonSerializer.SerializeToElement(q.AnswerKey);

            foreach (var accepted in key.GetProperty("accepted").EnumerateArray())
            {
                var text = accepted.GetString()!;
                var answer = JsonSerializer.SerializeToElement(new { text });

                Assert.True(AnswerChecker.IsCorrect(question, answer), $"{q.Code}: {text}");
            }
        }
    }

    [Fact]
    public void JavaBasics2_RejectsAnUnrelatedAnswer()
    {
        var q = JavaBasics2.Questions[0];
        var answer = JsonSerializer.SerializeToElement(new { text = "System.out.println(1 + 1);" });

        Assert.False(AnswerChecker.IsCorrect(QuestionOf(q), answer));
    }

    [Fact]
    public async Task JavaBasics2_SeedsFiveQuestionsIntoNodeSix()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("practice-content-" + Guid.NewGuid())
            .Options;
        await using var db = new AppDbContext(options);

        var section = new LearnSection { Title = "Introduction to Java", SortOrder = 1 };
        var node = new LearnNode
        {
            Title = "Java Basics 2", Subtitle = "Practice",
            NodeType = NodeType.Practice, SortOrder = 6
        };
        section.Nodes.Add(node);
        db.LearnSections.Add(section);
        await db.SaveChangesAsync();

        await PracticeContent.SeedAsync(db);

        var seeded = await db.NodeQuestions
            .Where(nq => nq.LearnNodeId == node.Id)
            .Include(nq => nq.Question)
            .OrderBy(nq => nq.SortOrder)
            .ToListAsync();

        Assert.Equal(5, seeded.Count);
        Assert.All(seeded, nq => Assert.Equal(QuestionType.FillBlank, nq.Question!.Type));
        Assert.Equal("java-basics-2-v2.q1", seeded[0].Question!.Code);
    }
}
