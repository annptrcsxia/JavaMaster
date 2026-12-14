using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Data;

/// <summary>
/// The Final Test is one Project question. The five steps and the editor live in
/// Test.html; the server only needs the question row so step 5 can be checked by
/// compiling the whole program.
/// </summary>
public static class TestContent
{
    public const string QuestionCode = "final-test.project";

    // The wording used before the units step was named. It is only replaced when
    // the row still matches it, so a professor's rewrite is never overwritten.
    public const string LegacyPrompt = "Build the Student Information project: print the heading, create the variables, and print the four details.";
    public const string ProjectPrompt = "Build the Student Information project: print the heading, create the String, int and double variables, calculate unitsEnrolled as 6 + 18, and print the four details.";

    public static async Task SeedAsync(AppDbContext db)
    {
        var node = await db.LearnNodes
            .Include(n => n.NodeQuestions)
            .FirstOrDefaultAsync(n => n.SortOrder == 7 && n.NodeType == NodeType.Test);
        if (node == null) return;

        // Text belongs to the database once it is there, so it is only written when empty.
        if (string.IsNullOrEmpty(node.IntroText))
            node.IntroText = "Build one small Java program, one step at a time. Only the last step is checked.";
        if (string.IsNullOrEmpty(node.OutroText))
            node.OutroText = "You built the Student Information project. Introduction to Java is complete.";

        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Title == "Final Test");
        if (topic == null)
        {
            topic = new Topic { Title = "Final Test" };
            db.Topics.Add(topic);
            await db.SaveChangesAsync();
        }

        var question = await db.Questions.FirstOrDefaultAsync(q => q.Code == QuestionCode);
        if (question == null)
        {
            question = new Question
            {
                Code = QuestionCode,
                Topic = topic,
                Purpose = QuestionPurpose.Lesson,
                Type = QuestionType.Project,
                Prompt = ProjectPrompt,
                Payload = "{}",
                AnswerKey = System.Text.Json.JsonSerializer.Serialize(new
                {
                    correctMessage = "You built the Student Information project!",
                    output = ""
                }),
                Explanation = "Check each step: the heading, the String, int and double variables, the units calculation, and the four printed lines.",
                Difficulty = 3,
                IsActive = true
            };
            db.Questions.Add(question);
        }
        else if (question.Prompt == LegacyPrompt)
        {
            // Databases seeded before the units step was named get the clarified
            // prompt, but only while the row still has the old seeded wording.
            question.Prompt = ProjectPrompt;
        }

        if (!node.NodeQuestions.Any(nq => nq.QuestionId == question.Id))
        {
            var link = new NodeQuestion { LearnNodeId = node.Id, Question = question, SortOrder = 1 };
            db.NodeQuestions.Add(link);
            node.NodeQuestions.Add(link);
        }

        await db.SaveChangesAsync();
    }
}
