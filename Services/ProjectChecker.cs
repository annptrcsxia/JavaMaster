using System.Text.RegularExpressions;

namespace JavaMaster.Api.Services;

public static class ProjectChecker
{
    private static readonly Regex[] Required =
    {
        new(@"System\.out\.println\(\s*""Student Information""\s*\)\s*;"),
        new(@"\bString\s+name\s*=\s*"".+""\s*;"),
        new(@"\bint\s+age\s*=\s*\d+\s*;"),
        new(@"\bdouble\s+gpa\s*=\s*\d+(\.\d+)?\s*;"),
        new(@"\bint\s+unitsEnrolled\s*=\s*6\s*\+\s*18\s*;"),
        new(@"""Name:\s*""\s*\+\s*name"),
        new(@"""Age:\s*""\s*\+\s*age"),
        new(@"""GPA:\s*""\s*\+\s*gpa"),
        new(@"""Units enrolled:\s*""\s*\+\s*unitsEnrolled"),
    };

    public static bool IsCorrect(string code, string? stdout)
    {
        if (string.IsNullOrWhiteSpace(code) || stdout == null) return false;
        if (!Required.All(r => r.IsMatch(code))) return false;

        var lines = stdout.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                          .Select(l => l.Trim()).ToArray();
        return lines.Length == 5
            && lines[0] == "Student Information"
            && Regex.IsMatch(lines[1], @"^Name: .+$")
            && Regex.IsMatch(lines[2], @"^Age: \d+$")
            && Regex.IsMatch(lines[3], @"^GPA: \d+(\.\d+)?$")
            && lines[4] == "Units enrolled: 24";
    }
}