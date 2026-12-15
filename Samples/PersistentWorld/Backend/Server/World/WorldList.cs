using Game.Logic;
using Metaplay.Core;
using System;

namespace Game.Server.World
{
    /// <summary>
    /// What a world's database row says about the world, as the world list and the LiveOps Dashboard need it.
    /// The world writes these values into its row every time it saves (<see cref="PersistedWorld"/>), so they are as fresh as the row.
    /// </summary>
    public readonly record struct WorldSummary(
        EntityId    WorldId,
        string      Name,
        MapLayoutId LayoutId,
        bool        IsFinal,
        int         AllotmentCount,
        int         VacantAllotments,
        int         PlayersOnline,
        int         VisitorsOnline,
        int         PlayerLimitOverride,
        MetaTime    WrittenAt);

    /// <summary>
    /// The rules of the "world list", the list of worlds that a player can choose from: what an entry shows, given a world's row, and
    /// the order that the entries come in.
    /// </summary>
    public static class WorldList
    {
        /// <summary>
        /// A row that hasn't been written for this long belongs to a world that isn't running, so nobody is in it.
        /// A running world rewrites its row every half a minute or so, and its final save as it stops writes nobody online.
        /// So this matters only for a world whose server stopped without that final save, such as on a crashed node.
        /// </summary>
        public static readonly MetaDuration StaleAfter = MetaDuration.FromMinutes(3);

        /// <summary>
        /// The most worlds that one list holds, unless the server's options say otherwise (<c>GameTimings:WorldListSize</c>).
        /// The E2E harness raises that option, so that all the worlds of a whole test run fit.
        /// </summary>
        public const int MaxEntries = 100;

        /// <summary>
        /// Returns whether the world is considered to be running, as far as its row says.
        /// A world that stops cleanly marks its last write as final.
        /// A world that stopped without that save, such as on a crashed node, is taken to have stopped once its row is older than
        /// <see cref="StaleAfter"/>.
        /// </summary>
        public static bool IsRunning(WorldSummary summary, MetaTime now) => !summary.IsFinal && now - summary.WrittenAt <= StaleAfter;

        /// <summary>Returns how many players are in the world as of its row: none if the row says it isn't running.</summary>
        public static int GetPlayersOnline(WorldSummary summary, MetaTime now) => IsRunning(summary, now) ? summary.PlayersOnline : 0;

        /// <summary>Returns the world's player limit: its own, or <paramref name="defaultPlayerLimit"/> when it has none.</summary>
        public static int GetPlayerLimit(WorldSummary summary, int defaultPlayerLimit)
            => summary.PlayerLimitOverride > 0 ? summary.PlayerLimitOverride : defaultPlayerLimit;

        /// <summary>
        /// Returns the list entry for a world, for a player who does or doesn't own an allotment there (<paramref name="ownsAllotment"/>).
        /// </summary>
        public static WorldListEntry CreateEntry(WorldSummary summary, int defaultPlayerLimit, bool ownsAllotment, MetaTime now)
        {
            int playersOnline  = GetPlayersOnline(summary, now);
            int visitorsOnline = IsRunning(summary, now) ? summary.VisitorsOnline : 0;
            int playerLimit    = GetPlayerLimit(summary, defaultPlayerLimit);

            int  visitorRoom = WorldModel.GetVisitorRoom(playerLimit, numOwnedAllotments: summary.AllotmentCount - summary.VacantAllotments);
            bool isFull      = !ownsAllotment && visitorsOnline >= visitorRoom;

            return new WorldListEntry(summary.WorldId, summary.Name, playersOnline, playerLimit, summary.VacantAllotments, summary.AllotmentCount, ownsAllotment, isFull);
        }

        /// <summary>
        /// Compares two entries by list order, for sorting the list:
        /// <list type="number">
        /// <item>worlds where the player owns allotments;</item>
        /// <item>worlds that a visitor can join;</item>
        /// <item>full worlds.</item>
        /// </list>
        /// Within each group, the worlds with the most vacant allotments come first, and then they are sorted by name and id, so that
        /// worlds that tie keep their places from one refresh to the next.
        /// </summary>
        public static int Compare(WorldListEntry a, WorldListEntry b)
        {
            int result = b.OwnsAllotment.CompareTo(a.OwnsAllotment);
            if (result == 0)
                result = a.IsFull.CompareTo(b.IsFull);
            if (result == 0)
                result = b.VacantAllotments.CompareTo(a.VacantAllotments);
            if (result == 0)
                result = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            if (result == 0)
                result = a.WorldId.CompareTo(b.WorldId);
            return result;
        }
    }
}
