namespace JavaMaster.Api.Entities;

public class QuizAnswer
{
    public int Id { get; set; }
    public int QuizId { get; set; }
    public int PlayerId { get; set; }
    public int ItemPosition { get; set; }
    public int Choice { get; set; }
    public string? AnswerJson { get; set; }           // matching / fill / drag answers
    public bool IsCorrect { get; set; }
    public int Points { get; set; }
    public DateTime AnsweredAt { get; set; } = DateTime.UtcNow;
}