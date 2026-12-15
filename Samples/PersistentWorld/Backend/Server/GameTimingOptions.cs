using Game.Logic;
using Game.Server.World;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Core;
using System;

namespace Game.Server
{
    /// <summary>
    /// Timings for certain game operations, as runtime options.
    /// This exists for testing.
    /// <para>
    /// The defaults are the game's, and no options file changes them.
    /// Only the E2E harness (<c>run_e2e.py</c>, with <c>e2e.toml</c>) does, on its own stack.
    /// It shortens the timings, so that tests complete faster.
    /// </para>
    /// </summary>
    [RuntimeOptions("GameTimings", isStatic: true, "How long the server waits before it refreshes the world list and before an empty world stops, how many worlds the list holds, and how often a world sends its ticks to its players.")]
    public class GameTimingOptions : RuntimeOptionsBase
    {
        [MetaDescription("The shortest time between two saves that a world schedules because players came or went, so that its row's player count follows them. The world list is read from the rows.")]
        public TimeSpan MinScheduledPersistInterval { get; private set; } = TimeSpan.FromSeconds(5);

        [MetaDescription("How long a world keeps running after its last player has left, unless something else keeps it awake.")]
        public TimeSpan WorldEmptyLinger { get; private set; } = TimeSpan.FromSeconds(5);

        [MetaDescription("The most worlds a player's world list holds, those with the most vacant allotments; the worlds where the player owns allotments are added to it.")]
        public int WorldListSize { get; private set; } = WorldList.MaxEntries;

        [MetaDescription("How often a world with players in it runs the ticks that have come due and sends them to every player in it. An action is sent the moment it runs, with the ticks due by then, whatever this is. Zero sends each tick as it comes due, at the model's own rate. The web client can't read this and has its own copy (ClientTimings.WorldSendInterval), which must be changed with it.")]
        public TimeSpan WorldTickIntervalWithClients { get; private set; } = TimeSpan.FromSeconds(1);
    }
}
