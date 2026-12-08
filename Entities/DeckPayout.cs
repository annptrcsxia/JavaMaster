namespace JavaMaster.Api.Entities;

public class DeckPayout
{
    public int UserId { get; set; }
    public int DeckId { get; set; }
    public DateOnly Date { get; set; }      // Philippine day, same clock as the streak
    public int PaidPercent { get; set; }    // 0 to 100: how much of the full reward was paid that day
}