namespace JavaMaster.Api.Entities;

public class DeckAttempt
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int DeckId { get; set; }
    public int Accuracy { get; set; }          // 0 to 100
    public int FirstTryCorrect { get; set; }
    public int Total { get; set; }
    public bool OutOfHearts { get; set; }
    public bool Failed { get; set; }           // 40% or below, or out of hearts
    public int XpEarned { get; set; }
    public int CoinsEarned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}