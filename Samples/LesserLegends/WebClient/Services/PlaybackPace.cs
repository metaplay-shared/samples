namespace WebClient.Services;

/// <summary>How fast the battle screen plays its events back: the share of each beat it waits out.</summary>
public static class PlaybackPace
{
    /// <summary>
    /// The share of a beat the enemy phase waits out. The player only watches it, and it grows with every wave, so it
    /// plays faster than the party's turns.
    /// </summary>
    public const double EnemyPhase = 0.55;

    /// <summary>
    /// The share of a beat to wait out, with <paramref name="queued"/> events still to play. A long queue plays faster,
    /// so the board always catches up. Never under 0.15, so a hit's flash and lunge still last a frame or more.
    /// </summary>
    public static double Factor(int queued, bool enemyPhase)
        => Math.Max(0.15, (queued > 40 ? 0.15 : queued > 16 ? 0.45 : 1.0) * (enemyPhase ? EnemyPhase : 1.0));
}
