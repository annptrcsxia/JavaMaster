using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Entities;

[Index(nameof(Username), IsUnique = true)]
public class User
{
    public int Id { get; set; }
    public string MicrosoftObjectId { get; set; } = "";
    public string Email { get; set; } = "";
    public string? StudentNumber { get; set; }
    public string FullName { get; set; } = "";

    // Username + password login. The password is stored hashed, never as typed.
    [MaxLength(30)]
    public string? Username { get; set; }
    public string? PasswordHash { get; set; }
    public UserRole Role { get; set; } = UserRole.Student;

    // The profile the learner edits on the profile page.
    public string? School { get; set; }
    public string? Grade { get; set; }
    public string? AvatarPath { get; set; }

    public int TotalXp { get; set; }
    public DateTime XpUpdatedAt { get; set; } = DateTime.UtcNow;
    public int Coins { get; set; }
    public int CurrentStreak { get; set; }
    public int LongestStreak { get; set; }
    public DateOnly? LastActivityDate { get; set; }

    public bool MusicOn { get; set; } = true;
    public bool SfxOn { get; set; } = true;
    public bool NotifSoundOn { get; set; } = true;

    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}