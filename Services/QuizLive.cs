using System.Text.Json;
using JavaMaster.Api.Entities;

namespace JavaMaster.Api.Services;

public static class QuizLive
{
    public static bool IsLive(string type) => GameRules.DeckQuestionTypes.Contains(type);
    public static bool IsChoice(string type) => type is "multiple-choice" or "true-false";

    // Choice types only
    public static (string[] Options, int Correct) Read(QuizItem item)
    {
        using var doc = JsonDocument.Parse(item.Data);
        var root = doc.RootElement;

        if (item.Type == "true-false")
            return (new[] { "True", "False" }, root.GetProperty("answer").GetBoolean() ? 0 : 1);

        var options = root.GetProperty("options").EnumerateArray()
            .Select(o => o.GetString() ?? "").ToArray();
        return (options, root.GetProperty("correct").GetInt32());
    }

    // What the student may see. Never the answers.
    public static Dictionary<string, object> View(QuizItem item)
    {
        using var doc = JsonDocument.Parse(item.Data);
        var root = doc.RootElement;
        var v = new Dictionary<string, object>();

        switch (item.Type)
        {
            case "multiple-choice":
            case "true-false":
                v["options"] = Read(item).Options;
                break;

            case "matching":
            {
                var pairs = root.GetProperty("pairs").EnumerateArray()
                    .Select(p => (Left: Str(p, "item"), Right: Str(p, "answer"))).ToList();
                var rights = pairs.Select(p => p.Right).ToList();
                v["items"] = pairs.Select(p => p.Left).ToList();
                v["matches"] = Shuffle(rights, item.Id, rights);
                break;
            }

            default:
            {
                var answers = root.GetProperty("answers").EnumerateArray()
                    .Select(a => a.GetString() ?? "").ToList();
                v["blanks"] = answers.Count;
                v["parts"] = root.GetProperty("parts").EnumerateArray()
                    .Select(p => p.TryGetProperty("blank", out var b)
                        ? (object)new { blank = b.GetInt32() }
                        : new { text = Str(p, "text") })
                    .ToList();

                if (item.Type == "drag-drop-code")
                {
                    var chips = answers.ToList();
                    if (root.TryGetProperty("decoys", out var d) && d.ValueKind == JsonValueKind.Array)
                        chips.AddRange(d.EnumerateArray().Select(x => x.GetString() ?? ""));
                    v["chips"] = Shuffle(chips, item.Id, null);
                }
                break;
            }
        }
        return v;
    }

    public static bool Grade(QuizItem item, int choice, JsonElement? answer)
    {
        if (IsChoice(item.Type)) return choice == Read(item).Correct;

        using var doc = JsonDocument.Parse(item.Data);
        var root = doc.RootElement;

        if (item.Type == "matching")
        {
            var truth = root.GetProperty("pairs").EnumerateArray()
                .Select(p => (Left: Str(p, "item"), Right: Str(p, "answer"))).ToList();
            var got = Arr(answer, "pairs")
                .Select(p => (Left: Str(p, "item"), Right: Str(p, "answer"))).ToList();
            return got.Count == truth.Count
                && got.Distinct().Count() == got.Count
                && got.All(truth.Contains);
        }

        // fill-blank-code and drag-drop-code
        var want = root.GetProperty("answers").EnumerateArray().Select(a => Norm(a.GetString())).ToList();
        var have = Arr(answer, "answers")
            .Select(a => Norm(a.ValueKind == JsonValueKind.String ? a.GetString() : "")).ToList();
        return have.Count == want.Count && have.Zip(want).All(t => t.First == t.Second);
    }

    public static string AnswerText(QuizItem item)
    {
        using var doc = JsonDocument.Parse(item.Data);
        var root = doc.RootElement;

        if (item.Type == "multiple-choice")
        {
            var (options, correct) = Read(item);
            return options[correct];
        }
        if (item.Type == "true-false")
            return root.GetProperty("answer").GetBoolean() ? "True" : "False";
        if (item.Type == "matching")
            return string.Join(", ", root.GetProperty("pairs").EnumerateArray()
                .Select(p => Str(p, "item") + " → " + Str(p, "answer")));

        return string.Join(", ", root.GetProperty("answers").EnumerateArray()
            .Select(a => a.GetString() ?? ""));
    }

    // ---------- helpers ----------

    private static string Str(JsonElement el, string prop) =>
        el.ValueKind == JsonValueKind.Object
        && el.TryGetProperty(prop, out var v)
        && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static string Norm(string? s) =>
        new string((s ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static JsonElement[] Arr(JsonElement? answer, string prop)
    {
        if (answer == null || answer.Value.ValueKind != JsonValueKind.Object)
            return Array.Empty<JsonElement>();
        if (!answer.Value.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<JsonElement>();
        return arr.EnumerateArray().ToArray();
    }

    // Same order every poll (seeded by item id). avoid = no row lines up with the original.
    private static List<string> Shuffle(List<string> src, int seed, List<string>? avoid)
    {
        var rng = new Random(seed);
        var a = src.ToList();
        for (var tries = 0; tries < 30; tries++)
        {
            for (var i = a.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (a[i], a[j]) = (a[j], a[i]);
            }
            if (avoid == null || a.Count < 2 || !a.Where((x, i) => x == avoid[i]).Any()) break;
        }
        return a;
    }
}