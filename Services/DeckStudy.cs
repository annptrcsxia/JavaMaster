using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JavaMaster.Api.Services;

public record DeckCheckResult(bool Correct, int[] Wrong);

/// <summary>
/// Reads the deck builder's card JSON, makes a player-safe copy (no answer
/// keys), and checks answers for the Study Deck page.
/// </summary>
public static class DeckStudy
{
    public static JsonElement? CardAt(string cardsJson, int index)
    {
        var root = ParseCards(cardsJson);
        if (root.ValueKind != JsonValueKind.Array) return null;
        var cards = root.EnumerateArray().ToList();
        return index >= 0 && index < cards.Count ? cards[index] : null;
    }

    public static List<object> Questions(string cardsJson) =>
        PlayableQuestions(cardsJson).Select(q => q.Question).ToList();

    public static List<int> QuestionIndexes(string cardsJson) =>
        PlayableQuestions(cardsJson).Select(q => q.Index).ToList();

    private static IEnumerable<(int Index, object Question)> PlayableQuestions(string cardsJson)
    {
        var root = ParseCards(cardsJson);
        if (root.ValueKind != JsonValueKind.Array) yield break;

        var index = 0;
        foreach (var card in root.EnumerateArray())
        {
            var question = Sanitize(index, card);
            if (question != null) yield return (index, question);
            index++;
        }
    }

    public static bool IsCorrect(JsonElement card, JsonElement answer) =>
        Check(card, answer).Correct;

    public static DeckCheckResult Check(JsonElement card, JsonElement answer)
    {
        try
        {
            return Str(card, "type") switch
            {
                "multiple-choice" => Result(Selected(answer) == Int(card, "correct")),
                "true-false" => Result(Selected(answer) == (Bool(card, "answer") ? 0 : 1)),
                "matching" => Matching(card, answer),
                "fill-blank-code" => Fill(card, answer),
                "drag-drop-code" => Drag(card, answer),
                _ => Result(false)
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException
                                      or KeyNotFoundException or FormatException)
        {
            return Result(false);   // a wrongly shaped answer is simply wrong
        }
    }

    /// <summary>The correct answer, returned only when the player asks to reveal it.</summary>
    public static object? Reveal(JsonElement card) => Str(card, "type") switch
    {
        "multiple-choice" => new { selected = Int(card, "correct") },
        "true-false" => new { selected = Bool(card, "answer") ? 0 : 1 },
        "matching" => new
        {
            pairs = Pairs(card).Select(p => new[] { p.Item, p.Answer }).ToArray()
        },
        "fill-blank-code" => new { blanks = Answers(card) },
        "drag-drop-code" => new { chips = Answers(card) },
        _ => null
    };

    /// <summary>
    /// A hint for multiple choice / true or false: one wrong option that the
    /// player has not removed yet.
    /// </summary>
    public static int? Hint(JsonElement card, IReadOnlyCollection<int> exclude)
    {
        var type = Str(card, "type");
        if (type != "multiple-choice" && type != "true-false") return null;

        var optionCount = type == "true-false" ? 2 : Arr(card, "options").Length;
        var correct = type == "true-false"
            ? (Bool(card, "answer") ? 0 : 1)
            : Int(card, "correct");

        var wrong = Enumerable.Range(0, optionCount)
            .Where(i => i != correct && !exclude.Contains(i))
            .ToList();

        return wrong.Count == 0 ? null : wrong[Random.Shared.Next(wrong.Count)];
    }

    private static object? Sanitize(int index, JsonElement card)
    {
        var type = Str(card, "type");
        var question = Str(card, "question");
        switch (type)
        {
            case "multiple-choice":
            {
                var options = Arr(card, "options").Select(Trimmed).ToArray();
                return options.Length < 2
                    ? null
                    : new { index, type, question, options };
            }
            case "true-false":
                return new { index, type, question, options = new[] { "True", "False" } };
            case "matching":
            {
                var pairs = Pairs(card);
                if (pairs.Count < 2) return null;

                var left = pairs.Select(p => p.Item).ToArray();
                var right = pairs.Select(p => p.Answer).ToArray();
                Shuffle(left);
                Shuffle(right);
                return new { index, type, question, left, right };
            }
            case "fill-blank-code":
            {
                var answers = Answers(card);
                return answers.Length == 0
                    ? null
                    : new { index, type, question, code = CodeLines(card), blankCount = answers.Length };
            }
            case "drag-drop-code":
            {
                var answers = Answers(card);
                if (answers.Length == 0) return null;
                var chips = answers.Concat(Arr(card, "decoys").Select(Trimmed)
                    .Where(s => s.Length > 0)).ToArray();
                Shuffle(chips);
                return new { index, type, question, code = CodeLines(card), blankCount = answers.Length, chips };
            }
            default:
                return null;
        }
    }

    private static DeckCheckResult Matching(JsonElement card, JsonElement answer)
    {
        var given = Arr(answer, "pairs")
            .Select(p => (
                Item: p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2 ? Trimmed(p[0]) : "",
                Answer: p.ValueKind == JsonValueKind.Array && p.GetArrayLength() >= 2 ? Trimmed(p[1]) : ""))
            .ToList();
        var expected = Pairs(card);
        if (given.Count != expected.Count) return Result(false);

        var used = new bool[expected.Count];
        var wrong = new List<int>();
        for (var i = 0; i < given.Count; i++)
        {
            var g = given[i];
            var found = -1;
            for (var k = 0; k < expected.Count; k++)
            {
                if (!used[k] && expected[k].Item == g.Item && expected[k].Answer == g.Answer)
                {
                    found = k;
                    break;
                }
            }
            if (found < 0) wrong.Add(i);
            else used[found] = true;
        }
        return Result(wrong.Count == 0, wrong);
    }

    private static DeckCheckResult Fill(JsonElement card, JsonElement answer)
    {
        var given = Arr(answer, "blanks").Select(Trimmed).ToList();
        var expected = Answers(card);
        if (given.Count != expected.Length) return Result(false);

        var wrong = given.Select((g, i) => i)
            .Where(i => Norm(given[i]) != Norm(expected[i]))
            .ToArray();
        return Result(wrong.Length == 0, wrong);
    }

    private static DeckCheckResult Drag(JsonElement card, JsonElement answer)
    {
        var given = Arr(answer, "chips").Select(Trimmed).ToList();
        var expected = Answers(card);
        if (given.Count != expected.Length) return Result(false);

        var wrong = given.Select((g, i) => i)
            .Where(i => given[i] != expected[i])
            .ToArray();
        return Result(wrong.Length == 0, wrong);
    }

    private static DeckCheckResult Result(bool correct, IEnumerable<int>? wrong = null) =>
        new(correct, correct ? Array.Empty<int>() : (wrong ?? Array.Empty<int>()).ToArray());

    private static List<(string Item, string Answer)> Pairs(JsonElement card) =>
        Arr(card, "pairs")
            .Select(p => (Item: Str(p, "item").Trim(), Answer: Str(p, "answer").Trim()))
            .Where(p => p.Item.Length > 0 && p.Answer.Length > 0)
            .ToList();

    private static string[] Answers(JsonElement card) =>
        Arr(card, "answers").Select(Trimmed).Where(s => s.Length > 0).ToArray();

    private static string[] CodeLines(JsonElement card)
    {
        var sb = new StringBuilder();
        foreach (var part in Arr(card, "parts"))
        {
            if (part.TryGetProperty("blank", out var blank) && blank.ValueKind == JsonValueKind.Number)
                sb.Append('{').Append(blank.GetInt32()).Append('}');
            else
                sb.Append(Str(part, "text"));
        }
        return sb.ToString()
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');
    }

    private static string Norm(string value) =>
        Regex.Replace(value.Trim(), @"\s+", " ");

    private static JsonElement ParseCards(string cardsJson)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(cardsJson); }
        catch (JsonException) { return JsonSerializer.Deserialize<JsonElement>("[]"); }
    }

    private static int Selected(JsonElement answer) => answer.GetProperty("selected").GetInt32();

    private static int Int(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1;

    private static bool Bool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string Str(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object
        && el.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static JsonElement[] Arr(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object
        && el.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().ToArray()
            : Array.Empty<JsonElement>();

    private static string Trimmed(JsonElement el) =>
        el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "").Trim() : "";

    private static void Shuffle<T>(T[] items)
    {
        for (var i = items.Length - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
