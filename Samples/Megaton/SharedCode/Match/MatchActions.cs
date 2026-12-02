using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// The match action codes (6101-6199). Action codes are unique across the whole game, so they must not collide
    /// with <see cref="ActionCodes"/>.
    /// </summary>
    public static class MatchActionCodes
    {
        public const int MatchLaunchMissile  = 6101;
        public const int MatchSetCpuControl  = 6102;
    }

    [MetaSerializable]
    public abstract class MatchAction : ModelAction<MatchModel>
    {
    }

    /// <summary>
    /// An action a client sends. The server executes it and then sends it to every client in the match, the sender
    /// included.
    /// </summary>
    [ModelActionExecuteFlags(ModelActionExecuteFlags.FollowerSynchronized)]
    public abstract class MatchClientAction : MatchAction
    {
        /// <summary>
        /// The server calls this before it executes an action from the client of <paramref name="issuer"/>. An
        /// override can fill in members the client must not choose. Returning false rejects the action.
        /// </summary>
        public virtual bool ValidateOnServer(EntityId issuer) => true;
    }

    /// <summary>
    /// An action the server starts. The server executes it and sends it to every client in the match.
    /// </summary>
    [ModelActionExecuteFlags(ModelActionExecuteFlags.LeaderSynchronized)]
    public abstract class MatchServerAction : MatchAction
    {
    }

    /// <summary>
    /// Hands a player's nation to the player, or to the CPU (<see cref="MatchNationState.IsCpuControlled"/>). The
    /// server hands a nation to its player when the player's session joins the match.
    /// A CPU nation is always played by the CPU, so the action does not apply to one.
    /// </summary>
    [ModelAction(MatchActionCodes.MatchSetCpuControl)]
    public class MatchSetCpuControl : MatchServerAction
    {
        public EntityId PlayerId        { get; private set; }
        public bool     IsCpuControlled { get; private set; }

        MatchSetCpuControl() { }
        public MatchSetCpuControl(EntityId playerId, bool isCpuControlled)
        {
            PlayerId        = playerId;
            IsCpuControlled = isCpuControlled;
        }

        public override MetaActionResult InvokeExecute(MatchModel match, bool commit)
        {
            if (MatchModel.IsCpuNation(PlayerId) || !match.Nations.TryGetValue(PlayerId, out MatchNationState nation))
                return MatchActionResults.NotAParticipant;

            if (commit)
                nation.IsCpuControlled = IsCpuControlled;
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Launches a ready warhead at a city of another nation. The server sets <see cref="Owner"/> to the sending
    /// player in <see cref="ValidateOnServer"/>, so a client cannot launch another nation's warheads.
    /// </summary>
    [ModelAction(MatchActionCodes.MatchLaunchMissile)]
    public class MatchLaunchMissile : MatchClientAction
    {
        public WarheadType Warhead         { get; private set; }
        public EntityId    TargetNation    { get; private set; }
        public int         TargetCityIndex { get; private set; }
        public EntityId    Owner           { get; private set; }

        MatchLaunchMissile() { }
        public MatchLaunchMissile(WarheadType warhead, EntityId targetNation, int targetCityIndex)
        {
            Warhead = warhead;
            TargetNation = targetNation;
            TargetCityIndex = targetCityIndex;
        }

        public override bool ValidateOnServer(EntityId issuer)
        {
            Owner = issuer;
            return true;
        }

        public override MetaActionResult InvokeExecute(MatchModel match, bool commit)
            => match.TryLaunch(Owner, Warhead, TargetNation, TargetCityIndex, commit);
    }

    public static class MatchActionResults
    {
        public static readonly MetaActionResult RoundNotActive      = new MetaActionResult(nameof(RoundNotActive));
        public static readonly MetaActionResult NotAParticipant     = new MetaActionResult(nameof(NotAParticipant));
        public static readonly MetaActionResult WarheadNotReady     = new MetaActionResult(nameof(WarheadNotReady));
        public static readonly MetaActionResult InvalidTarget       = new MetaActionResult(nameof(InvalidTarget));
    }
}
