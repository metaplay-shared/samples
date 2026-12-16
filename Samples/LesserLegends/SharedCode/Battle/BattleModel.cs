using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace Game.Logic
{
    /// <summary>Client-side hooks of a battle. The web client repaints and animates from these.</summary>
    public interface IBattleModelClientListener
    {
        /// <summary>An action is about to execute. The events it emits follow, then <see cref="OnActionExecuted"/>.</summary>
        void OnActionStarting(BattleAction action) { }
        /// <summary>The rules resolved something on the board.</summary>
        void OnBattleEvent(BattleEvent ev);
        /// <summary>An action finished executing. State that no event describes (seats, clocks) may have changed.</summary>
        void OnActionExecuted();
    }

    public class EmptyBattleModelClientListener : IBattleModelClientListener
    {
        public static readonly EmptyBattleModelClientListener Instance = new EmptyBattleModelClientListener();

        public void OnBattleEvent(BattleEvent ev) { }
        public void OnActionExecuted() { }
    }

    /// <summary>
    /// One co-op battle: two seats against the waves of an island. Everything here is public to both players,
    /// which is the design: hands and piles are open information.
    /// <para>
    /// Only the battle's host (the server actor) issues actions. Clients send intents, the host checks them
    /// against this model and publishes the resulting action, and every client replays it.
    /// </para>
    /// </summary>
    [MetaSerializableDerived(10)]
    [SupportedSchemaVersions(1, 1)]
    public class BattleModel : MultiplayerModelBase<BattleModel>
    {
        /// <summary>The most figures a battle can hold, heroes included. Felled enemies stay in <see cref="Figures"/>.</summary>
        public const int MaxFigures = 64;

        [MetaMember(1)]  public BattlePhase      Phase      { get; set; }
        [MetaMember(2)]  public List<BattleSeat> Seats      { get; set; } = new List<BattleSeat>();
        [MetaMember(3)]  public BattleTimings    Timings    { get; set; }
        [MetaMember(4)]  public BattlePacing     Pacing     { get; set; } = new BattlePacing();
        [MetaMember(6)]  public IslandId         Island     { get; set; }
        [MetaMember(7)]  public int              Round      { get; set; }
        [MaxCollectionSize(MaxFigures)]
        [MetaMember(8)]  public List<Figure>     Figures    { get; set; } = new List<Figure>();
        [MetaMember(9)]  public List<HeroState>  Heroes     { get; set; } = new List<HeroState>();
        [MetaMember(15)] public int              Score      { get; set; }
        [MetaMember(16)] public int              Kills      { get; set; }
        /// <summary>The seat that has called a retreat the other seat has not answered, or -1.</summary>
        [MetaMember(17)] public int              RetreatCalledBy { get; set; } = BattleSeats.None;
        /// <summary>The party's single veto against a retreat has been spent.</summary>
        [MetaMember(18)] public bool             RetreatVetoUsed { get; set; }
        [MetaMember(19)] public BattleResult     Result     { get; set; }
        /// <summary>Per seat: the player's account has recorded the result, or needs none because the player declined the battle (<see cref="BattleSeatDeclined"/>).</summary>
        [MetaMember(20)] public List<bool>       ResultAcked { get; set; } = new List<bool> { false, false };
        [MetaMember(21)] public int              NextFigureId { get; set; }
        /// <summary>Counts executed actions, so a host can tell whether a scheduled step is still current.</summary>
        [MetaMember(22)] public int              ActionCount { get; set; }
        /// <summary>The seat whose retreat call was vetoed this round, or -1. That seat cannot call again until the next round.</summary>
        [MetaMember(23)] public int              RetreatVetoedSeat { get; set; } = BattleSeats.None;
        /// <summary>Gold the party has looted from felled enemies.</summary>
        [MetaMember(24)] public int              Gold       { get; set; }

        [IgnoreDataMember] public IBattleModelClientListener ClientListener { get; set; } = EmptyBattleModelClientListener.Instance;

        // The model's clock only supplies CurrentTime for deadlines. Nothing happens on a tick.
        public override int TicksPerSecond => 1;
        public override void OnTick() { }
        public override void OnFastForwardTime(MetaDuration elapsedTime) { }

        public SharedGameConfig Content => (SharedGameConfig)GameConfig;

        public IslandInfo IslandInfo => Island != null ? Content.Islands[Island] : null;
        public BattleMap  Map        => IslandInfo?.Map;

        public bool IsEnded => Phase == BattlePhase.Ended;

        public void Emit(BattleEvent ev) => ClientListener.OnBattleEvent(ev);

        public override string GetDisplayNameForDashboard()
        {
            if (Seats.Count < BattleSeats.Count)
                return EntityId.ToString();
            return $"{Seats[0].Name} & {Seats[1].Name}";
        }

        /// <summary>The seats a player holds: none, one, or both in a solo battle where the player plays both heroes.</summary>
        public List<int> SeatsOfPlayer(EntityId playerId)
        {
            List<int> seats = new List<int>();
            for (int seat = 0; seat < Seats.Count; seat++)
            {
                if (playerId.IsValid && Seats[seat].PlayerId == playerId)
                    seats.Add(seat);
            }
            return seats;
        }

        /// <summary>Whether one player holds both seats, which makes the battle a solo battle with two heroes.</summary>
        public bool IsOnePlayer => Seats.Count == BattleSeats.Count && Seats[0].Kind == SeatKind.Human && Seats[0].PlayerId.IsValid
                                && Seats[0].PlayerId == Seats[1].PlayerId;

        /// <summary>
        /// Whether another person plays in the battle beside the player of <paramref name="seat"/>, so there is someone to
        /// signal: not the sidekick, and not a person whose seat the sidekick has taken over.
        /// </summary>
        public bool HasHumanPartner(int seat) => !IsOnePlayer && Seats[BattleSeats.Other(seat)] is { Kind: SeatKind.Human, IsBotDriven: false };

        /// <summary>Whether the player of <paramref name="seat"/> also plays the hero of <paramref name="other"/>: it is the same seat, or one player holds both.</summary>
        public bool IsPlayedWith(int seat, int other) => seat == other || IsOnePlayer;

        /// <summary>The figure of a seat's hero. Heroes are created first, so the figure id is the seat.</summary>
        public Figure HeroFigure(int seat) => Figures[seat];

        public Figure FigureById(int id)
        {
            foreach (Figure figure in Figures)
            {
                if (figure.Id == id)
                    return figure;
            }
            return null;
        }

        /// <summary>The living figure standing on a hex, or null.</summary>
        public Figure FigureAt(Hex hex)
        {
            foreach (Figure figure in Figures)
            {
                if (figure.Alive && figure.Pos == hex)
                    return figure;
            }
            return null;
        }

        public int AliveEnemyCount
        {
            get
            {
                int count = 0;
                foreach (Figure figure in Figures)
                {
                    if (!figure.IsHero && figure.Alive)
                        count++;
                }
                return count;
            }
        }

        /// <summary>Whether a seat may play during the party turn: it is the party turn and the hero has not ended its part.</summary>
        public bool IsHeroActing(int seat)
            => Phase == BattlePhase.Heroes && BattleSeats.IsValid(seat) && seat < Heroes.Count && !Heroes[seat].TurnEnded;

        public bool AllSeatsAcked
        {
            get
            {
                for (int seat = 0; seat < Seats.Count; seat++)
                {
                    if (Seats[seat].Kind == SeatKind.Human && !ResultAcked[seat])
                        return false;
                }
                return true;
            }
        }
    }
}
