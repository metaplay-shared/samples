using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Game.Logic
{
    [MetaSerializable]
    public enum MatchPhase
    {
        /// <summary>
        /// The briefing before the round. No warhead charges, no nation can launch, and the round timer has not
        /// started.
        /// </summary>
        Starting = 0,

        /// <summary> The round is in progress. </summary>
        Active = 1,

        /// <summary> The round is over and <see cref="MatchModel.Winner"/> is set. </summary>
        Ended = 2,
    }

    /// <summary>
    /// The warhead sizes. A larger warhead removes more population and takes longer to charge
    /// (<see cref="MatchModel.GetWarheadSpec"/>).
    /// </summary>
    [MetaSerializable]
    public enum WarheadType
    {
        Mt10  = 0,
        Mt20  = 1,
        Mt50  = 2,
        Mt100 = 3,
    }

    /// <summary>
    /// Tuning for one <see cref="WarheadType"/>. <see cref="Megatons"/> is also the population the warhead removes
    /// from the city it hits. <see cref="ChargeTicks"/> is how long the warhead takes to charge.
    /// </summary>
    public readonly struct WarheadSpec
    {
        public readonly int Megatons;
        public readonly int ChargeTicks;

        public WarheadSpec(int megatons, int buildTicks)
        {
            Megatons = megatons;
            ChargeTicks = buildTicks;
        }
    }

    [MetaSerializable]
    public class CityState
    {
        [MetaMember(1)] public int Population { get; set; }

        public bool IsDestroyed => Population <= 0;

        public CityState() { }
        public CityState(int population) { Population = population; }
    }

    /// <summary>
    /// One nation's state in a match. The nation holds at most one warhead of each <see cref="WarheadType"/>: the
    /// warhead is either ready in <see cref="ReadyWarheads"/> or charging in <see cref="ChargeReadyTicks"/>.
    /// </summary>
    [MetaSerializable]
    public class MatchNationState
    {
        [MetaMember(1)] public string            Name          { get; set; }
        [MetaMember(2)] public List<CityState>   Cities        { get; set; } = new List<CityState>();
        [MetaMember(3)] public List<WarheadType> ReadyWarheads { get; set; } = new List<WarheadType>();

        /// <summary>
        /// The tick at which each charging warhead size moves into <see cref="ReadyWarheads"/>.
        /// <see cref="MatchModel.OnTick"/> starts a charge for every size that is neither ready nor charging, so a
        /// launched size starts charging again on the next tick.
        /// </summary>
        [MetaMember(4)] public MetaDictionary<WarheadType, long> ChargeReadyTicks { get; set; } = new MetaDictionary<WarheadType, long>();

        /// <summary> The nation's position in <see cref="MatchModel.Nations"/>, set by <see cref="MatchModel.AddNation"/>. </summary>
        [MetaMember(5)] public int SeatIndex { get; set; }

        /// <summary> How many missiles the nation has launched. Numbers its missiles (see <see cref="MissileIds"/>). </summary>
        [MetaMember(6)] public int LaunchCount { get; set; }

        /// <summary>
        /// Whether the CPU plays this player's nation, which it does until the player's session joins the match
        /// (<see cref="MatchSetCpuControl"/>). Always false for a CPU nation, which the CPU plays anyway.
        /// </summary>
        [MetaMember(7)] public bool IsCpuControlled { get; set; }

        /// <summary> The id the nation's next launched missile gets. </summary>
        public int NextMissileId => MissileIds.Create(SeatIndex, LaunchCount + 1);

        public bool HasReady(WarheadType type) => ReadyWarheads.Contains(type);

        public bool IsCharging(WarheadType type) => ChargeReadyTicks.ContainsKey(type);

        /// <summary> The tick at which <paramref name="type"/> becomes ready. Valid only while it charges. </summary>
        public long GetChargeReadyTick(WarheadType type) => ChargeReadyTicks[type];

        /// <summary> True once every city of the nation is destroyed. </summary>
        public bool IsEliminated
        {
            get
            {
                for (int ndx = 0; ndx < Cities.Count; ndx++)
                {
                    if (!Cities[ndx].IsDestroyed)
                        return false;
                }
                return true;
            }
        }

        public int TotalPopulation
        {
            get
            {
                int total = 0;
                for (int ndx = 0; ndx < Cities.Count; ndx++)
                    total += Cities[ndx].Population;
                return total;
            }
        }

        public List<int> GetAliveCityIndices()
        {
            List<int> alive = new List<int>();
            for (int ndx = 0; ndx < Cities.Count; ndx++)
            {
                if (!Cities[ndx].IsDestroyed)
                    alive.Add(ndx);
            }
            return alive;
        }

        public MatchNationState() { }

        public MatchNationState(string name, IEnumerable<int> cityPopulations)
        {
            Name = name;
            foreach (int population in cityPopulations)
                Cities.Add(new CityState(population));
        }
    }

    /// <summary>
    /// A missile id packs the launching nation's seat index with the nation's launch number. Ids are therefore
    /// unique within a match without a match-wide counter, and a nation's next id follows from the nation's state
    /// alone. Ids are positive 31-bit ints, so the renderer receives them as exact JavaScript numbers.
    /// </summary>
    public static class MissileIds
    {
        public const int SequenceBits = 20;
        public const int MaxSeats     = 1 << (31 - SequenceBits);
        public const int MaxSequence  = (1 << SequenceBits) - 1;

        /// <summary> The id of the <paramref name="sequence"/>th (1-based) missile launched from seat <paramref name="seatIndex"/>. </summary>
        public static int Create(int seatIndex, int sequence)
        {
            if (seatIndex < 0 || seatIndex >= MaxSeats)
                throw new ArgumentOutOfRangeException(nameof(seatIndex), seatIndex, "Seat index out of missile id range");
            if (sequence < 1 || sequence > MaxSequence)
                throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Launch number out of missile id range");
            return (seatIndex << SequenceBits) | sequence;
        }
    }

    /// <summary>
    /// A missile in flight toward one city of another nation.
    /// </summary>
    [MetaSerializable]
    public class InFlightMissile
    {
        /// <summary> Unique within the match: the launcher's seat and launch number (see <see cref="MissileIds"/>). </summary>
        [MetaMember(1)] public int         Id              { get; set; }
        [MetaMember(2)] public EntityId    Owner           { get; set; }
        [MetaMember(3)] public EntityId    TargetNation    { get; set; }
        [MetaMember(4)] public int         TargetCityIndex { get; set; }
        [MetaMember(5)] public long        LaunchTick      { get; set; }
        [MetaMember(6)] public long        ImpactTick      { get; set; }
        [MetaMember(7)] public WarheadType Warhead         { get; set; }

        /// <summary>
        /// Index of the owner's city the missile launched from. It is model state so that every client draws the same
        /// arc.
        /// </summary>
        [MetaMember(8)] public int         SourceCityIndex { get; set; }

        public InFlightMissile() { }
        public InFlightMissile(int id, EntityId owner, EntityId targetNation, int targetCityIndex, int sourceCityIndex, WarheadType warhead, long launchTick, long impactTick)
        {
            Id = id;
            Owner = owner;
            TargetNation = targetNation;
            TargetCityIndex = targetCityIndex;
            SourceCityIndex = sourceCityIndex;
            Warhead = warhead;
            LaunchTick = launchTick;
            ImpactTick = impactTick;
        }
    }

    /// <summary>
    /// The model of one match. The server owns it, and every client in the match runs a copy in step with the server.
    /// The rules must therefore be deterministic: they read only model state, and they use integer or fixed-point
    /// math. The CPU's nations are played from <see cref="OnTick"/> under the same rules, so they need no messages.
    /// </summary>
    [MetaSerializableDerived(100)]
    [SupportedSchemaVersions(1, 1)]
    public class MatchModel : MultiplayerModelBase<MatchModel>
    {
        public const int TicksPerSecondConst  = 10;
        public const int RoundDurationSeconds = 5 * 60;
        public const int RoundDurationTicks   = RoundDurationSeconds * TicksPerSecondConst;

        // Length of the Starting phase.
        public const int StartDelaySeconds = 5;
        public const int StartDelayTicks   = StartDelaySeconds * TicksPerSecondConst;

        public const int NationsPerMatch         = 4;
        public const int CitiesPerNation         = 4;
        public const int PopulationPerCity        = 100;
        // The total population a nation starts with. The server splits it across the nation's cities with
        // SplitPopulationRandomly, so PopulationPerCity is the average city.
        public const int TotalPopulationPerNation = CitiesPerNation * PopulationPerCity;
        // Every warhead size has the same travel time.
        public const int MissileTravelSeconds     = 8;
        public const int MissileTravelTicks       = MissileTravelSeconds * TicksPerSecondConst;

        // The average number of launches per second of a CPU-played nation that has a ready warhead. RunCpuNations applies
        // it as a chance per tick.
        public const int CpuAvgLaunchesPerSecond = 1;

        public override int TicksPerSecond => TicksPerSecondConst;

        /// <summary>
        /// The tuning of each warhead size, indexed by the <see cref="WarheadType"/> value. A new size needs a new
        /// enum value and a new row here, in the same order.
        /// </summary>
        static readonly WarheadSpec[] WarheadSpecs =
        {
            new WarheadSpec( 10,  6 * TicksPerSecondConst), // Mt10
            new WarheadSpec( 20,  8 * TicksPerSecondConst), // Mt20
            new WarheadSpec( 50, 15 * TicksPerSecondConst), // Mt50
            new WarheadSpec(100, 30 * TicksPerSecondConst), // Mt100
        };

        /// <summary> All warhead sizes, smallest to largest. </summary>
        public static readonly WarheadType[] WarheadTypes = (WarheadType[])Enum.GetValues(typeof(WarheadType));

        public static WarheadSpec GetWarheadSpec(WarheadType type)
        {
            int index = (int)type;
            if (index < 0 || index >= WarheadSpecs.Length)
                throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown warhead type");
            return WarheadSpecs[index];
        }

        [IgnoreDataMember] public IMatchModelClientListener ClientListener { get; set; } = EmptyMatchModelClientListener.Instance;

        [MetaMember(1)] public MatchPhase                                 Phase        { get; set; }
        [MetaMember(2)] public MetaDictionary<EntityId, MatchNationState> Nations      { get; set; } = new MetaDictionary<EntityId, MatchNationState>();
        [MetaMember(3)] public List<InFlightMissile>                      Missiles     { get; set; } = new List<InFlightMissile>();
        [MetaMember(4)] public long                                       RoundEndTick { get; set; }
        [MetaMember(5)] public EntityId                                   Winner       { get; set; } = EntityId.None;

        /// <summary>
        /// Whether <paramref name="nationId"/> is a CPU nation rather than a player. No actor owns a CPU nation's id,
        /// so messages are never sent to it.
        /// </summary>
        public static bool IsCpuNation(EntityId nationId) => nationId.IsOfKind(EntityKindGame.CpuNation);

        /// <summary>
        /// Whether the CPU plays <paramref name="nation"/>: a CPU nation, or a player's nation the CPU took over
        /// (<see cref="MatchNationState.IsCpuControlled"/>).
        /// </summary>
        public static bool IsPlayedByCpu(EntityId nationId, MatchNationState nation) => IsCpuNation(nationId) || nation.IsCpuControlled;

        /// <summary> Seats <paramref name="nation"/> as <paramref name="nationId"/> in the next seat. </summary>
        public void AddNation(EntityId nationId, MatchNationState nation)
        {
            if (Nations.ContainsKey(nationId))
                throw new InvalidOperationException($"Nation {nationId} is already seated");
            nation.SeatIndex = Nations.Count;
            Nations.Add(nationId, nation);
        }

        public override void OnTick()
        {
            // The round timer starts when the briefing ends.
            if (Phase == MatchPhase.Starting)
            {
                if (CurrentTick >= StartDelayTicks)
                {
                    Phase = MatchPhase.Active;
                    RoundEndTick = CurrentTick + RoundDurationTicks;
                }
                return;
            }

            if (Phase != MatchPhase.Active)
                return;

            foreach (MatchNationState nation in Nations.Values)
            {
                if (nation.IsEliminated)
                    continue;

                foreach (WarheadType type in WarheadTypes)
                {
                    if (nation.HasReady(type))
                        continue;

                    if (nation.ChargeReadyTicks.TryGetValue(type, out long readyAtTick))
                    {
                        if (CurrentTick >= readyAtTick)
                        {
                            nation.ChargeReadyTicks.Remove(type);
                            nation.ReadyWarheads.Add(type);
                        }
                    }
                    else
                    {
                        nation.ChargeReadyTicks[type] = CurrentTick + GetWarheadSpec(type).ChargeTicks;
                    }
                }
            }

            ResolveImpacts();
            RunCpuNations();

            // The round ends when at most one nation survives or the round timer runs out. A match with a single
            // nation ends only on the timer.
            if ((CountAliveNations() <= 1 && Nations.Count > 1) || CurrentTick >= RoundEndTick)
            {
                Phase = MatchPhase.Ended;
                Winner = ComputeWinner();
                ClientListener.MatchChanged();
            }
        }

        public override void OnFastForwardTime(MetaDuration elapsedTime)
        {
            // Nothing to do: every rule reads CurrentTick, and no rule reads the wall clock.
        }

        void ResolveImpacts()
        {
            for (int ndx = Missiles.Count - 1; ndx >= 0; ndx--)
            {
                InFlightMissile missile = Missiles[ndx];
                if (CurrentTick < missile.ImpactTick)
                    continue;

                Missiles.RemoveAt(ndx);
                ClientListener.MatchChanged();

                if (!Nations.TryGetValue(missile.TargetNation, out MatchNationState target) || target.IsEliminated)
                    continue;
                if (missile.TargetCityIndex < 0 || missile.TargetCityIndex >= target.Cities.Count)
                    continue;

                CityState city = target.Cities[missile.TargetCityIndex];
                if (city.IsDestroyed)
                    continue;

                city.Population = Math.Max(0, city.Population - GetWarheadSpec(missile.Warhead).Megatons);
            }
        }

        /// <summary>
        /// Plays the CPU's nations. A nation with a ready warhead has a fixed chance per tick to launch one at a
        /// random city of another nation. Every random choice must come from <see cref="CreateCpuRng"/>, so that the server
        /// and every client make the same choices.
        /// </summary>
        void RunCpuNations()
        {
            foreach ((EntityId nationId, MatchNationState nation) in Nations)
            {
                if (!IsPlayedByCpu(nationId, nation) || nation.ReadyWarheads.Count == 0 || nation.IsEliminated)
                    continue;

                RandomPCG rng = CreateCpuRng(nationId);

                // The chance is fixed-point (F64). Floating-point results can differ between platforms, which would
                // make the server and a client disagree about a launch.
                F64 launchChance = F64.Ratio(CpuAvgLaunchesPerSecond, TicksPerSecondConst);
                if (rng.NextF64() < launchChance &&
                    TryPickCpuTarget(nationId, rng, out EntityId targetNation, out int targetCityIndex))
                {
                    TryLaunch(nationId, rng.Choice(nation.ReadyWarheads), targetNation, targetCityIndex, commit: true);
                }
            }
        }

        /// <summary>
        /// The random generator of one nation for the current tick. The seed mixes
        /// <see cref="IMultiplayerModel.TimeAtFirstTick"/>, which differs for every match, the nation's id and the
        /// current tick. All three are synchronized model state, so the server and every client draw the same values.
        /// </summary>
        RandomPCG CreateCpuRng(EntityId nationId)
        {
            return CreateRng((ulong)TimeAtFirstTick.MillisecondsSinceEpoch, nationId.Value, (ulong)CurrentTick);
        }

        /// <summary> A deterministic RNG whose seed mixes three values, so each combination gets its own stream. </summary>
        static RandomPCG CreateRng(ulong a, ulong b, ulong c) =>
            RandomPCG.CreateFromSeed(a * 0x9E3779B97F4A7C15ul ^ b * 0xC2B2AE3D27D4EB4Ful ^ c);

        #region Shared mutation helpers (used by both client actions and CPU launches)

        /// <summary>
        /// Checks that <paramref name="owner"/> can launch a ready <paramref name="type"/> warhead at a surviving city
        /// of another surviving nation. With <paramref name="commit"/>, also launches it: the warhead leaves
        /// <see cref="MatchNationState.ReadyWarheads"/> and the missile lands <see cref="MissileTravelTicks"/> later.
        /// </summary>
        public MetaActionResult TryLaunch(EntityId owner, WarheadType type, EntityId targetNation, int targetCityIndex, bool commit)
        {
            if (Phase != MatchPhase.Active)
                return MatchActionResults.RoundNotActive;
            if (!Nations.TryGetValue(owner, out MatchNationState attacker) || attacker.IsEliminated)
                return MatchActionResults.NotAParticipant;
            if (!attacker.HasReady(type))
                return MatchActionResults.WarheadNotReady;
            if (targetNation == owner)
                return MatchActionResults.InvalidTarget;
            if (!Nations.TryGetValue(targetNation, out MatchNationState target) || target.IsEliminated)
                return MatchActionResults.InvalidTarget;
            if (targetCityIndex < 0 || targetCityIndex >= target.Cities.Count || target.Cities[targetCityIndex].IsDestroyed)
                return MatchActionResults.InvalidTarget;

            if (commit)
            {
                attacker.ReadyWarheads.Remove(type);
                int missileId = attacker.NextMissileId;
                attacker.LaunchCount++;
                InFlightMissile missile = new InFlightMissile(
                    id:              missileId,
                    owner:           owner,
                    targetNation:    targetNation,
                    targetCityIndex: targetCityIndex,
                    sourceCityIndex: PickLaunchSourceCity(attacker, owner, targetNation, targetCityIndex),
                    warhead:         type,
                    launchTick:      CurrentTick,
                    impactTick:      CurrentTick + MissileTravelTicks);
                Missiles.Add(missile);
                ClientListener.MatchChanged();
            }
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Picks the surviving city of <paramref name="attacker"/> that a missile launches from, or city 0 if none
        /// survives. <see cref="MatchLaunchMissile"/> runs on the server and on every client, so the pick must depend only
        /// on the arguments. It must not use <see cref="HashCode"/>, whose seed differs for every process. The client
        /// also calls this method for the launch flash it shows before the missile exists.
        /// </summary>
        public static int PickLaunchSourceCity(MatchNationState attacker, EntityId owner, EntityId targetNation, int targetCityIndex)
        {
            List<int> aliveCities = attacker.GetAliveCityIndices();
            if (aliveCities.Count == 0)
                return 0;

            return CreateRng(owner.Value, targetNation.Value, (ulong)(uint)targetCityIndex).Choice(aliveCities);
        }

        #endregion

        #region Queries

        public int CountAliveNations()
        {
            int count = 0;
            foreach (MatchNationState nation in Nations.Values)
            {
                if (!nation.IsEliminated)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Picks a random surviving nation other than <paramref name="cpuNationId"/>, then a random surviving city of that
        /// nation. Returns false if no other nation survives.
        /// </summary>
        bool TryPickCpuTarget(EntityId cpuNationId, RandomPCG rng, out EntityId targetNation, out int targetCityIndex)
        {
            targetNation = EntityId.None;
            targetCityIndex = -1;

            List<EntityId> candidates = new List<EntityId>();
            foreach ((EntityId nationId, MatchNationState nation) in Nations)
            {
                if (nationId != cpuNationId && !nation.IsEliminated)
                    candidates.Add(nationId);
            }
            if (candidates.Count == 0)
                return false;

            targetNation = rng.Choice(candidates);
            targetCityIndex = rng.Choice(Nations[targetNation].GetAliveCityIndices());
            return true;
        }

        /// <summary>
        /// Returns the surviving nation with the most population, or <see cref="EntityId.None"/> if no nation
        /// survives. In a tie, the nation seated first wins.
        /// </summary>
        EntityId ComputeWinner()
        {
            EntityId winner = EntityId.None;
            int bestPopulation = -1;
            foreach ((EntityId nationId, MatchNationState nation) in Nations)
            {
                if (nation.IsEliminated)
                    continue;

                int population = nation.TotalPopulation;
                if (population > bestPopulation)
                {
                    bestPopulation = population;
                    winner = nationId;
                }
            }
            return winner;
        }

        #endregion

        /// <summary>
        /// Splits <paramref name="total"/> across <paramref name="cityCount"/> cities at random. The parts sum to
        /// exactly <paramref name="total"/>. The method uses only integer math, so the same seed gives the same split
        /// on every platform.
        /// </summary>
        public static int[] SplitPopulationRandomly(int total, int cityCount, RandomPCG rng)
        {
            // Every weight is in [35, 135), so no city is much smaller than the others.
            int[] weights = new int[cityCount];
            int weightSum = 0;
            for (int ndx = 0; ndx < cityCount; ndx++)
            {
                weights[ndx] = 35 + rng.NextInt(100);
                weightSum += weights[ndx];
            }

            int[] populations = new int[cityCount];
            int[] remainders = new int[cityCount];
            int allocated = 0;
            for (int ndx = 0; ndx < cityCount; ndx++)
            {
                populations[ndx] = total * weights[ndx] / weightSum;
                remainders[ndx] = total * weights[ndx] % weightSum;
                allocated += populations[ndx];
            }

            // Integer division leaves fewer than cityCount units unallocated. The cities with the largest remainders
            // get one unit each, and the first city wins a tie.
            int leftover = total - allocated;
            for (int n = 0; n < leftover; n++)
            {
                int best = 0;
                for (int ndx = 1; ndx < cityCount; ndx++)
                {
                    if (remainders[ndx] > remainders[best])
                        best = ndx;
                }
                populations[best] += 1;
                remainders[best] = -1; // each city receives at most one leftover unit
            }

            return populations;
        }

        public override string GetDisplayNameForDashboard() => $"Megaton Match ({Nations.Count} nations)";
    }

    /// <summary>
    /// What the <see cref="MatchModel"/> reports to the client that runs it.
    /// </summary>
    public interface IMatchModelClientListener
    {
        /// <summary>
        /// A missile was launched or landed, or the round ended. The charging of warheads is not reported.
        /// </summary>
        void MatchChanged();
    }

    public class EmptyMatchModelClientListener : IMatchModelClientListener
    {
        public static readonly EmptyMatchModelClientListener Instance = new EmptyMatchModelClientListener();

        public void MatchChanged() { }
    }

    /// <summary>
    /// The client side of a match. The SDK attaches it when the server associates the player with a match on
    /// <see cref="ClientSlotGame.Match"/>.
    /// </summary>
    public class MatchClient : MultiplayerEntityClientBase<MatchModel>
    {
        public override ClientSlot ClientSlot => ClientSlotGame.Match;
    }
}
