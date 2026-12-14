using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Services;

/// <summary>
/// Recognises the unique-index failures on Users, so a caller that lost a race
/// can answer "name taken" without turning every database error into the same
/// message. SQL Server reports which index rejected the row (error 2601/2627).
/// </summary>
public static class UserUniqueness
{
    public const string UsernameIndex = "IX_Users_Username";
    public const string EmailIndex = "IX_Users_Email";
    public const string ObjectIdIndex = "IX_Users_MicrosoftObjectId";

    /// <summary>
    /// A local account already owns this name. Local accounts keep the name in
    /// three columns (username, derived email, derived object id), so any of
    /// the three collisions means the name is not free.
    /// </summary>
    public static bool IsUsernameTaken(DbUpdateException ex) =>
        IsViolation(ex, UsernameIndex)
        || IsViolation(ex, EmailIndex)
        || IsViolation(ex, ObjectIdIndex);

    public static bool IsViolation(DbUpdateException ex, string indexName)
    {
        if (ex.GetBaseException() is not SqlException sql) return false;

        // 2601 = duplicate key row in a unique index, 2627 = unique constraint.
        if (sql.Number != 2601 && sql.Number != 2627) return false;

        return sql.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);
    }
}
