using Metaplay.Cloud.Sharding;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System;

namespace Game.Server.Custody
{
    /// <summary>
    /// Tells apart the ways that a custody delivery, a check-in to a world or a check-out to a player, can fail
    /// (<see cref="Game.Logic.CustodyRules"/>).
    /// </summary>
    public static class CustodyAskErrors
    {
        /// <summary>
        /// Returns whether a delivery failed because the receiver doesn't exist: it has no database row, or it is a world that was never
        /// set up.
        /// Only that failure is final.
        /// After any other failure, a timeout above all, the receiver may still have applied the delivery, so it is delivered again.
        /// </summary>
        public static bool IsNoSuchReceiver(Exception ex)
        {
            Exception cause = ex is AggregateException aggregate && aggregate.InnerExceptions.Count == 1 ? aggregate.InnerException : ex;
            return cause is EntityShard.EntityNotCreatedError || cause is InternalEntityAskNotSetUpRefusal;
        }
    }
}
