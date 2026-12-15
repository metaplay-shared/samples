using Dapper;
using Game.Logic;
using Metaplay.Cloud.Persistence;
using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// The game's queries on the worlds table.
    /// Worlds are spread over the database shards by id, so a query runs on every shard, or on each shard that holds the worlds it
    /// asks for, and the results are merged.
    /// That is how the SDK's own queries across shards work too (<c>MetaDatabaseGameServer.cs</c> in the SDK).
    /// </summary>
    public static class WorldDatabase
    {
        /// <summary>The summary columns of the worlds table: what the world list is built from, notably without the full saved state (<see cref="Metaplay.Server.MultiplayerEntity.PersistedMultiplayerEntityBase.Payload"/>).</summary>
        static readonly string SummaryColumns = string.Join(", ",
            nameof(PersistedWorld.EntityId),
            nameof(PersistedWorld.PersistedAt),
            nameof(PersistedWorld.Name),
            nameof(PersistedWorld.LayoutId),
            nameof(PersistedWorld.AllotmentCount),
            nameof(PersistedWorld.VacantAllotments),
            nameof(PersistedWorld.PlayersOnline),
            nameof(PersistedWorld.VisitorsOnline),
            nameof(PersistedWorld.PlayerLimitOverride),
            nameof(PersistedWorld.IsFinal));

        /// <summary>
        /// Returns the worlds with the most vacant allotments, up to <paramref name="count"/> of them.
        /// Rows that were created but never set up have no name, and are left out.
        /// </summary>
        public static async Task<List<WorldSummary>> QueryWorldsByVacantAllotmentsAsync(this MetaDatabase database, int count)
        {
            DatabaseItemSpec itemSpec = DatabaseTypeRegistry.GetItemSpec<PersistedWorld>();

            // Note: sorting needs to happen on two levels: per-shard in the SQL query,
            // and then the combined result in C#.

            string query =
                $"SELECT {SummaryColumns} FROM {itemSpec.TableName} " +
                $"WHERE {nameof(PersistedWorld.Name)} IS NOT NULL " +
                $"ORDER BY {nameof(PersistedWorld.VacantAllotments)} DESC, {nameof(PersistedWorld.EntityId)} LIMIT @Count";

            IEnumerable<PersistedWorld>[] shardResults = await Task.WhenAll(
                Enumerable.Range(0, database.NumActiveShards)
                .Select(shardNdx =>
                    database.Backend.DapperExecuteAsync(database.Throttle, DatabaseReplica.ReadOnly, itemSpec.TableName, shardNdx, "QueryWorldsByVacantAllotments", conn =>
                        conn.QueryAsync<PersistedWorld>(query, new { Count = count }))));

            return shardResults
                .SelectMany(rows => rows)
                .OrderByDescending(row => row.VacantAllotments)
                .ThenBy(row => row.EntityId, StringComparer.Ordinal)
                .Take(count)
                .Select(ToSummary)
                .ToList();
        }

        /// <summary>
        /// Returns the worlds with the given ids that exist and are set up, in no particular order.
        /// Each shard that holds any of the worlds is queried once, for all of its worlds.
        /// The rows are read from the primary rather than a read replica, so that a world set up a moment ago is seen.
        /// </summary>
        public static async Task<List<WorldSummary>> GetWorldsByIdAsync(this MetaDatabase database, IEnumerable<EntityId> worldIds)
        {
            DatabaseItemSpec itemSpec = DatabaseTypeRegistry.GetItemSpec<PersistedWorld>();
            string query =
                $"SELECT {SummaryColumns} FROM {itemSpec.TableName} " +
                $"WHERE {nameof(PersistedWorld.EntityId)} IN @Ids AND {nameof(PersistedWorld.Name)} IS NOT NULL";

            IEnumerable<PersistedWorld>[] shardResults = await Task.WhenAll(
                worldIds
                .Select(worldId => worldId.ToString())
                .GroupBy(itemSpec.GetKeyShardNdx)
                .Select(shard =>
                    database.Backend.DapperExecuteAsync(database.Throttle, DatabaseReplica.ReadWrite, itemSpec.TableName, shard.Key, "GetWorldsById", conn =>
                        conn.QueryAsync<PersistedWorld>(query, new { Ids = shard.ToArray() }))));

            return shardResults.SelectMany(rows => rows).Select(ToSummary).ToList();
        }

        /// <summary>The summary columns of a world's row.</summary>
        public static WorldSummary ToSummary(PersistedWorld row) => new WorldSummary(
            WorldId:             EntityId.ParseFromString(row.EntityId),
            Name:                row.Name,
            LayoutId:            MapLayoutId.FromString(row.LayoutId),
            IsFinal:             row.IsFinal,
            AllotmentCount:      row.AllotmentCount,
            VacantAllotments:    row.VacantAllotments,
            PlayersOnline:       row.PlayersOnline,
            VisitorsOnline:      row.VisitorsOnline,
            PlayerLimitOverride: row.PlayerLimitOverride,
            WrittenAt:           MetaTime.FromDateTime(DateTime.SpecifyKind(row.PersistedAt, DateTimeKind.Utc)));
    }
}
