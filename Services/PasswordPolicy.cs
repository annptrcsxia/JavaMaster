namespace JavaMaster.Api.Services;

/// <summary>
/// One place for the password rules, used by sign up and by change password so
/// the browser checklist and the server can never disagree.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    public static bool TryValidate(string? password, out string error)
    {
        password ??= "";

        if (password.Length < MinLength)
        {
            error = $"Password must be at least {MinLength} characters.";
            return false;
        }

        if (password.Length > MaxLength)
        {
            error = $"Password can be at most {MaxLength} characters.";
            return false;
        }

        if (!password.Any(char.IsUpper))
        {
            error = "Password must include at least one uppercase letter.";
            return false;
        }

        if (!password.Any(char.IsLower))
        {
            error = "Password must include at least one lowercase letter.";
            return false;
        }

        if (!password.Any(char.IsDigit))
        {
            error = "Password must include at least one number.";
            return false;
        }

        if (!password.Any(c => !char.IsLetterOrDigit(c)))
        {
            error = "Password must include at least one symbol.";
            return false;
        }

        error = "";
        return true;
    }

    /// <summary>The rules in a shape the sign-up checklist can render.</summary>
    public static object Describe() => new
    {
        minLength = MinLength,
        maxLength = MaxLength,
        requireUppercase = true,
        requireLowercase = true,
        requireNumber = true,
        requireSymbol = true,
        rules = new[]
        {
            $"At least {MinLength} characters",
            "At least one uppercase letter",
            "At least one lowercase letter",
            "At least one number",
            "At least one symbol"
        }
    };
}
