using Metaplay.Core;
using Metaplay.Core.MultiplayerEntity;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Models for the tests. <c>ClientCore.Tests</c> compiles this file too, so the client code's tests build
    /// their matches the same way.
    /// </summary>
    public static class TestModels
    {
        /// <summary>Starts <paramref name="model"/>'s timeline at tick 0, at <see cref="MetaTime.Epoch"/>.</summary>
        public static TModel StartTimeline<TModel>(TModel model) where TModel : IMultiplayerModel
        {
            model.ResetTime(MetaTime.Epoch);
            return model;
        }

        public static void Tick<TModel>(MultiplayerModelBase<TModel> model, int numTicks) where TModel : MultiplayerModelBase<TModel>
        {
            for (int ndx = 0; ndx < numTicks; ndx++)
                model.Tick(checksumCtx: null);
        }

        /// <summary>
        /// An active round that ends at <paramref name="roundEndTick"/>, with the given nations seated in order, each
        /// with full cities and nothing ready. A nation is a CPU if its id is a CPU nation id.
        /// </summary>
        public static MatchModel CreateActiveMatch(long roundEndTick, params EntityId[] nationIds)
        {
            MatchModel match = StartTimeline(new MatchModel());
            foreach (EntityId nationId in nationIds)
                match.AddNation(nationId, new MatchNationState($"Nation {nationId.Value}", Enumerable.Repeat(MatchModel.PopulationPerCity, MatchModel.CitiesPerNation)));
            match.Phase = MatchPhase.Active;
            match.RoundEndTick = roundEndTick;
            return match;
        }
    }
}
