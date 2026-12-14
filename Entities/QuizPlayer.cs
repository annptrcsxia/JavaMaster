namespace JavaMaster.Api.Entities;

public class QuizPlayer
{
    public int Id { get; set; }

    public int QuizId { get; set; }
    public Quiz? Quiz { get; set; }

    public string Name { get; set; } = "";
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public int Score { get; set; }
}