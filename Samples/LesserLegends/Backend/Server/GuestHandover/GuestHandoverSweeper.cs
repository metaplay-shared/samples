using Dapper;
using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Cloud.Persistence;
using Metaplay.Cloud.RuntimeOptions;
using Metaplay.Cloud.Sharding;
using Metaplay.Core;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.GuestHandover
{
    [EntityConfig]
    public class GuestHandoverSweeperConfig : EphemeralEntityConfig
    {
        public override EntityKind        EntityKind           => EntityKindGame.GuestHandoverSweeper;
        public override Type              EntityActorType      => typeof(GuestHandoverSweeper);
        public override NodeSetPlacement  NodeSetPlacement     => NodeSetPlacement.Service;
        public override IShardingStrategy ShardingStrategy     => ShardingStrategies.CreateSingletonService();
        public override TimeSpan          ShardShutdownTimeout => TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// Deletes expired guest handover codes (docs/design/installed-web-app.md). A code is minted whenever a Safari tab that could
    /// install the game starts a session, whether or not the player installs, so most codes are never exchanged. Expiry
    /// stops a code being traded. This stops its plaintext credential staying in the database. It runs whether or not
    /// <see cref="GuestHandoverOptions.Enabled"/> is set, since the rows minted before it was turned off still need
    /// deleting.
    /// </summary>
    public class GuestHandoverSweeper : EphemeralEntityActor
    {
        sealed class SweepTick
        {
            public static readonly SweepTick Instance = new SweepTick();
        }

        protected override AutoShutdownPolicy ShutdownPolicy => AutoShutdownPolicy.ShutdownNever();

        protected override Task Initialize()
        {
            TimeSpan interval = RuntimeOptionsRegistry.Instance.GetCurrent<GuestHandoverOptions>().SweepInterval;
            StartPeriodicTimer(interval < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : interval, SweepTick.Instance);
            return Task.CompletedTask;
        }

        [CommandHandler]
        async Task HandleSweepTick(SweepTick _)
        {
            int deleted = await DeleteExpiredAsync(MetaDatabase.Get(QueryPriority.Low), DateTime.UtcNow);
            if (deleted > 0)
                _log.Info("Deleted {Count} expired guest handover codes", deleted);
        }

        /// <summary>
        /// Delete every row a <see cref="GuestHandovers"/> exchange would refuse as expired at <paramref name="now"/>, which
        /// counts the expiry instant as expired. It reads no row, through the expiry's index.
        /// </summary>
        static async Task<int> DeleteExpiredAsync(MetaDatabase database, DateTime now)
        {
            string table = DatabaseTypeRegistry.GetItemSpec<PersistedGuestHandover>().TableName;
            string query = $"DELETE FROM {table} WHERE {nameof(PersistedGuestHandover.ExpiresAt)} <= @Now";
            int[]  counts = await Task.WhenAll(Enumerable.Range(0, database.NumActiveShards).Select(shard =>
                database.Backend.DapperExecuteAsync(database.Throttle, DatabaseReplica.ReadWrite, table, shard, "DeleteExpiredGuestHandovers",
                    conn => conn.ExecuteAsync(query, new { Now = now }))));
            return counts.Sum();
        }
    }
}
