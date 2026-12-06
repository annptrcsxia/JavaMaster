using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Data;

/// <summary>
/// The content of the Practice nodes on the Learn path (Java Basics 1 and 2).
/// Written into the database on start-up. Once a question is in the database it belongs to the database.
///
/// The learner types the code for the answer. The server compares it with the accepted answers.
/// A wrong answer may also be compiled when Practice:EnableCompiler is on, so javac can explain
/// the mistake (see README). The Explanation is a nudge, never the answer.
/// "tip" in the payload is the text shown by the page's Hint button.
/// </summary>
public static class PracticeContent
{
    public sealed record Q(
        string Code,
        string Prompt,
        object Payload,
        object AnswerKey,
        string Explanation);

    public sealed record Practice(int NodeOrder, string NodeTitle, string IntroText, string OutroText, Q[] Questions);

    public static readonly Practice[] Practices =
    {
        new(4, "Java Basics 1",
            "Practice what you learned about printing, variables and data types. Type the whole line for each task.",
            "You practiced printing output, declaring variables and choosing the right data types.\n\nNext up, learn how to calculate and compare values with operators and expressions.",
            new[]
        {
            new Q("java-basics-1-v2.q1",
                "Write code that prints <b>Hello, Java!</b> on the screen.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: every Java statement ends with a ;" },
                new { accepted = new[] { "System.out.println(\"Hello, Java!\");" }, caseSensitive = true,
                      output = "Hello, Java!", correctMessage = "You did it! That was your first line of Java." },
                "Check four things: the capital letter in System, the spelling of println, the text between the quotation marks, and the ; at the end."),

            new Q("java-basics-1-v2.q2",
                "Write code that prints <b>Hello</b> on one line and <b>Java</b> on the next line.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: use println twice, one for each line." },
                new { accepted = new[] { "System.out.println(\"Hello\");\nSystem.out.println(\"Java\");" }, caseSensitive = true,
                      output = "Hello\nJava", correctMessage = "Two lines, two printlns. Nice!" },
                "Each println prints one line. Use one for Hello and one for Java, each on its own line."),

            new Q("java-basics-1-v2.q3",
                "Create an <b>int</b> variable named <b>age</b> that stores <b>15</b>, then print it.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: a variable needs a type, a name and a value." },
                new { accepted = new[] { "int age = 15;\nSystem.out.println(age);", "int age=15;\nSystem.out.println(age);" }, caseSensitive = true,
                      output = "15", correctMessage = "Your first variable. Well done!" },
                "Start with the type, then the name, then = and the value. Print the variable on the next line."),

            new Q("java-basics-1-v2.q4",
                "Create a <b>String</b> variable named <b>name</b> that stores <b>\"Alex\"</b>, then print it.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: String is the type for text, and text goes inside quotes." },
                new { accepted = new[] { "String name = \"Alex\";\nSystem.out.println(name);", "String name=\"Alex\";\nSystem.out.println(name);" }, caseSensitive = true,
                      output = "Alex", correctMessage = "Text stored and printed. Great!" },
                "Text needs the type String with a capital S, and the text goes inside quotation marks. Then print the variable name."),

            new Q("java-basics-1-v2.q5",
                "Store the decimal number <b>3.14</b> in a variable named <b>pi</b>, then print it.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: whole numbers and decimals use different types." },
                new { accepted = new[] { "double pi = 3.14;\nSystem.out.println(pi);", "double pi=3.14;\nSystem.out.println(pi);" }, caseSensitive = true,
                      output = "3.14", correctMessage = "Practice complete! Great job!" },
                "Decimals need a different type than whole numbers, and Java type names are lowercase. Print pi on the next line.")
        }),

        // ------------------------------------------------------------ Java Basics 2
        new(6, "Java Basics 2",
            "Practice what you learned about operators and expressions. Type the whole line for each task.",
            "You practiced adding, finding remainders, multiplying decimals, comparing values and using shortcuts.\n\nNext up, put everything together and show what you can do.",
            new[]
        {
            new Q("java-basics-2-v2.q1",
                "Use <b>+</b> to add <b>10</b> and <b>5</b>, then print the result.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: put the calculation inside println(...)." },
                new { accepted = new[] { "System.out.println(10 + 5);", "System.out.println(10+5);" }, caseSensitive = true,
                      output = "15", correctMessage = "Yes! + adds the two numbers before println prints them." },
                "The + operator adds the two numbers. Keep the numbers and the semicolon in place, and put the calculation inside println(...)."),

            new Q("java-basics-2-v2.q2",
                "Use <b>%</b> to find the remainder when <b>8</b> is divided by <b>3</b>, then print it.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: % is the remainder operator." },
                new { accepted = new[] { "System.out.println(8 % 3);", "System.out.println(8%3);" }, caseSensitive = true,
                      output = "2", correctMessage = "Right! 8 divided by 3 leaves 2 over." },
                "The % operator gives what is left over after division. Put it between the two numbers."),

            new Q("java-basics-2-v2.q3",
                "Use <b>*</b> to multiply the decimal <b>9.5</b> by <b>2</b>, then print the result.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: use * between the decimal and the whole number." },
                new { accepted = new[] { "System.out.println(9.5 * 2);", "System.out.println(9.5*2);" }, caseSensitive = true,
                      output = "19.0", correctMessage = "Correct! A decimal times a whole number gives a decimal result." },
                "The * operator multiplies. Check the decimal point and keep the semicolon at the end."),

            new Q("java-basics-2-v2.q4",
                "Use the <b>less-than</b> operator (<b><</b>) to check whether <b>7</b> is less than <b>10</b>, then print the result.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: < gives true when the left side is smaller." },
                new { accepted = new[] { "System.out.println(7 < 10);", "System.out.println(7<10);" }, caseSensitive = true,
                      output = "true", correctMessage = "Right! 7 is less than 10, so the comparison prints true." },
                "The < operator compares two values and gives true or false. Keep the comparison inside println(...)."),

            new Q("java-basics-2-v2.q5",
                "Start <b>score</b> at <b>5</b>, use <b>+=</b> to add <b>3</b>, then print the new value.",
                new { template = new[] { "{{blank}}" }, tip = "Tip: score += 3 is a shortcut for score = score + 3." },
                new { accepted = new[]
                      {
                          "int score = 5;\nscore += 3;\nSystem.out.println(score);",
                          "int score=5;\nscore+=3;\nSystem.out.println(score);",
                          "int score = 5;\nscore+=3;\nSystem.out.println(score);",
                          "int score=5;\nscore += 3;\nSystem.out.println(score);"
                      }, caseSensitive = true,
                      output = "8", correctMessage = "Nice! += adds 3 to score, so it prints 8." },
                "The += shortcut adds to the current value and keeps the result. Create score first, then print it after the shortcut.")
        })
    };

    public static async Task SeedAsync(AppDbContext db)
    {
        var nodes = await db.LearnNodes
            .Include(n => n.NodeQuestions).ThenInclude(nq => nq.Question)
            .ToListAsync();

        foreach (var practice in Practices)
        {
            var node = nodes.FirstOrDefault(n => n.SortOrder == practice.NodeOrder && n.NodeType == NodeType.Practice);
            if (node == null) continue;

            // Text belongs to the database once it is there, so it is only written when empty.
            if (string.IsNullOrEmpty(node.IntroText)) node.IntroText = practice.IntroText;
            if (string.IsNullOrEmpty(node.OutroText)) node.OutroText = practice.OutroText;

            var topic = await db.Topics.FirstOrDefaultAsync(t => t.Title == practice.NodeTitle);
            if (topic == null)
            {
                topic = new Topic { Title = practice.NodeTitle };
                db.Topics.Add(topic);
                await db.SaveChangesAsync();
            }

            for (int i = 0; i < practice.Questions.Length; i++)
            {
                var def = practice.Questions[i];
                var question = await db.Questions.FirstOrDefaultAsync(q => q.Code == def.Code);

                if (question == null)
                {
                    question = new Question
                    {
                        Code = def.Code,
                        Topic = topic,
                        Purpose = QuestionPurpose.Lesson,
                        Type = QuestionType.FillBlank,
                        Prompt = def.Prompt,
                        CodeSnippet = null,
                        Payload = Json(def.Payload),
                        AnswerKey = Json(def.AnswerKey),
                        Explanation = def.Explanation,
                        Hint = null,               // Learn mode has no power-ups.
                        Difficulty = 1,
                        IsActive = true
                    };
                    db.Questions.Add(question);

                    var link = new NodeQuestion { LearnNodeId = node.Id, Question = question, SortOrder = i + 1 };
                    db.NodeQuestions.Add(link);
                    node.NodeQuestions.Add(link);
                }
                else if (!node.NodeQuestions.Any(nq => nq.QuestionId == question.Id))
                {
                    // The question exists but is not in this node yet.
                    var link = new NodeQuestion { LearnNodeId = node.Id, Question = question, SortOrder = i + 1 };
                    db.NodeQuestions.Add(link);
                    node.NodeQuestions.Add(link);
                }
            }
        }

        await db.SaveChangesAsync();
    }

    private static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);
}