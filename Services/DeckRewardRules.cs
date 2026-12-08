namespace JavaMaster.Api.Services;

public static class DeckRewardRules
{
    // 0 to 100: share of the full reward this run earns. 0 = failed, no rewards.
    public static int PercentFor(int accuracy, bool outOfHearts)
    {
        accuracy = Math.Clamp(accuracy, 0, 100);
        if (outOfHearts || accuracy <= GameRules.DeckFailAccuracy) return 0;

        foreach (var (min, percent) in GameRules.DeckRewardTiers)
            if (accuracy >= min) return percent;

        return 0;
    }
}