using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>The base class of every action on a <see cref="WorldModel"/>.</summary>
    [MetaSerializable]
    public abstract class WorldAction : ModelAction<WorldModel>
    {
    }

    /// <summary>
    /// An action that the server decides on and issues. Clients run it when it arrives, but can't issue it.
    /// </summary>
    [ModelActionExecuteFlags(ModelActionExecuteFlags.LeaderSynchronized)]
    public abstract class WorldServerAction : WorldAction
    {
    }

    /// <summary>
    /// An action that a client in the world issues.
    /// The server validates and runs it first, and then sends it to every client in the world.
    /// <para>
    /// A client action is always done by its sender's character:
    /// <list type="bullet">
    /// <item>The server fills in the sender (<see cref="PlayerId"/>), so that a client can't act as another player.</item>
    /// <item>The action is refused with <see cref="ActionResults.PlayerNotInWorld"/> if the sender's character isn't in the world.
    /// No client listener hears of that refusal, because the client shows the world only while its own character is in it.</item>
    /// <item>Otherwise the action runs (<see cref="Execute"/>), with the sender's character.</item>
    /// </list>
    /// </para>
    /// </summary>
    [ModelActionExecuteFlags(ModelActionExecuteFlags.FollowerSynchronized)]
    [MetaImplicitMembersRange(100, 110)]
    public abstract class WorldClientAction : WorldAction
    {
        /// <summary>The player who sent the action. The server fills this in.</summary>
        public EntityId PlayerId { get; private set; }

        /// <summary>
        /// Runs on the server just before the action executes there, against the model as it is at that moment.
        /// It fills in the sender (<see cref="PlayerId"/>), and (assuming the sender's character is in the world),
        /// fills in subclass-specific data that only the server may decide (<see cref="AugmentOnServer"/>).
        /// <para>
        /// If the sender's character isn't in the world, the action will get refused in <see cref="InvokeExecute"/>.
        /// </para>
        /// </summary>
        public bool ValidateOnServer(WorldModel model, EntityId issuer)
        {
            PlayerId = issuer;
            WorldCharacter character = model.Characters.GetValueOrDefault(issuer);
            if (character != null)
                AugmentOnServer(model, character);
            return true;
        }

        /// <summary>
        /// Fills in the action's members that only the server may decide, such as whether a dig finds the treasure (whose tile only the server knows).
        /// If the client filled in such members (which it isn't meant to), those are overwritten by the server.
        /// <para>
        /// It runs on the server just before the action executes there, against the same model state, and only if the sender's
        /// <paramref name="character"/> is in the world.
        /// <see cref="PlayerId"/> has already been set to the sender.
        /// </para>
        /// <para>
        /// For most actions, <see cref="PlayerId"/> is enough and this isn't overridden.
        /// </para>
        /// </summary>
        protected virtual void AugmentOnServer(WorldModel model, WorldCharacter character) { }

        /// <summary>
        /// Refuses the action if the sender's character isn't in the world, and otherwise runs it (<see cref="Execute"/>).
        /// </summary>
        public sealed override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            WorldCharacter character = model.Characters.GetValueOrDefault(PlayerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;
            return Execute(model, character, commit);
        }

        /// <summary>Runs the action for the sender, whose character in the world is <paramref name="character"/>.</summary>
        protected abstract MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit);
    }

    /// <summary>
    /// A player has entered the world, and their character appears.
    /// The world's actor issues this once both the player's session has entered the world and the world has accepted the player's check-in.
    /// </summary>
    [ModelAction(ActionCodes.WorldPlayerArrived)]
    public class WorldPlayerArrived : WorldServerAction
    {
        public EntityId PlayerId   { get; private set; }
        public string   PlayerName { get; private set; }
        public Outfit   Outfit     { get; private set; }
        public bool     IsAway     { get; private set; }

        WorldPlayerArrived() { }

        public WorldPlayerArrived(EntityId playerId, string playerName, Outfit outfit, bool isAway = false)
        {
            PlayerId   = playerId;
            PlayerName = playerName;
            Outfit     = outfit;
            IsAway     = isAway;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (!PlayerId.IsOfKind(EntityKindCore.Player))
                return ActionResults.InvalidPlayerId;
            if (model.Characters.ContainsKey(PlayerId))
                return ActionResults.PlayerAlreadyInWorld;

            if (commit)
            {
                MetaTime   now  = model.CurrentTime;
                IntVector2 tile = model.Layout.Spawn;
                Outfit     worn = MetaSerialization.CloneTagged(Outfit, MetaSerializationFlags.IncludeAll, model.LogicVersion, model.GameConfig);
                model.Characters[PlayerId] = new WorldCharacter(PlayerId, PlayerName, CharacterRoute.StandingAt(tile, now), Facing.South, worn)
                {
                    IsAway = IsAway,
                };

                // The owner's name shown on the player's allotments follows the name they arrive with, as the character's name does.
                foreach (AllotmentOwnership ownership in model.AllotmentOwners.Values)
                {
                    if (ownership.Owner == PlayerId)
                        ownership.OwnerName = PlayerName;
                }
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// A player has left the world, on purpose or because their session ended, and their character is removed.
    /// Their trade, if any, ends (<see cref="TradeRules.EndTradeOf"/>).
    /// </summary>
    [ModelAction(ActionCodes.WorldPlayerLeft)]
    public class WorldPlayerLeft : WorldServerAction
    {
        public EntityId PlayerId { get; private set; }

        WorldPlayerLeft() { }

        public WorldPlayerLeft(EntityId playerId)
        {
            PlayerId = playerId;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (!model.Characters.ContainsKey(PlayerId))
                return ActionResults.PlayerNotInWorld;

            if (commit)
            {
                TradeRules.EndTradeOf(model, PlayerId, TradeEndReason.Left);
                model.Characters.Remove(PlayerId);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// A player in the world has gone "away" or come back (<see cref="WorldCharacter.IsAway"/>).
    /// A player is away while its connection is lost, or its app is paused, but its session lingers on the server.
    /// The player comes back when its client is connected and running again.
    /// Going away ends the player's trade, if any (<see cref="TradeRules.EndTradeOf"/>).
    /// </summary>
    [ModelAction(ActionCodes.WorldPlayerAway)]
    public class WorldPlayerAway : WorldServerAction
    {
        public EntityId PlayerId { get; private set; }
        public bool     IsAway   { get; private set; }

        WorldPlayerAway() { }

        public WorldPlayerAway(EntityId playerId, bool isAway)
        {
            PlayerId = playerId;
            IsAway   = isAway;
        }

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            WorldCharacter character = model.Characters.GetValueOrDefault(PlayerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;

            if (commit)
            {
                character.IsAway = IsAway;
                if (IsAway)
                    TradeRules.EndTradeOf(model, PlayerId, TradeEndReason.Disconnected);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Walks the sender's character to <see cref="Destination"/>.
    /// <list type="bullet">
    /// <item>The client sends only where to go.</item>
    /// <item>The server finds the route (<see cref="RouteFinder"/>) in <see cref="AugmentOnServer"/>.
    /// The action carries the route to every client, so the clients don't each search the map.</item>
    /// </list>
    /// A move made mid-walk replaces the current route: the character finishes the step it is on, and then follows the new route from
    /// there.
    /// A destination that is outside the map, blocked, unreachable or too far is refused, and the character carries on as it was.
    /// </summary>
    [ModelAction(ActionCodes.WorldMoveCharacter)]
    public class WorldMoveCharacter : WorldClientAction
    {
        /// <summary>Where to go: the one thing that the client sends.</summary>
        public IntVector2       Destination   { get; private set; }

        /// <summary>
        /// How the server's route search ended. The server fills it in.
        /// The move is refused unless the route was found.
        /// </summary>
        public RouteOutcome     SearchOutcome { get; private set; }

        /// <summary>
        /// The route's turning points, from the tile that the character is on or stepping onto, to <see cref="Destination"/>.
        /// The server fills them in.
        /// </summary>
        public List<IntVector2> TurningPoints { get; private set; }

        WorldMoveCharacter() { }

        public WorldMoveCharacter(IntVector2 destination)
        {
            Destination = destination;
        }

        /// <summary>
        /// Finds the route from where the sender's character is now.
        /// This runs on the server just before the action executes, against the same model state, so the route starts where the
        /// character is when the action executes.
        /// </summary>
        protected override void AugmentOnServer(WorldModel model, WorldCharacter character)
        {
            CharacterPose     pose   = model.GetPose(character, model.CurrentTime);
            RouteSearchResult search = RouteFinder.Find(model.Layout, pose.StepTo, Destination);
            SearchOutcome = search.Outcome;
            TurningPoints = search.Outcome == RouteOutcome.Found ? RouteFinder.ToTurningPoints(search.Tiles) : null;
        }

        /// <summary>
        /// Runs the move.
        /// If the move is refused, this tells the model's client listener (<see cref="IWorldModelClientListener.OnMoveRefused"/>),
        /// because nothing in the model shows that the move didn't happen.
        /// The server sends a refused client action back only to its sender, so only the sender's client hears of it.
        /// </summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Move(model, character, commit);
            if (commit && !result.IsSuccess)
                model.ClientListener.OnMoveRefused(PlayerId, Destination, result);
            return result;
        }

        MetaActionResult Move(WorldModel model, WorldCharacter character, bool commit)
        {
            switch (SearchOutcome)
            {
                case RouteOutcome.Found:        break;
                case RouteOutcome.OutsideMap:   return ActionResults.MoveDestinationOutsideMap;
                case RouteOutcome.Blocked:      return ActionResults.MoveDestinationBlocked;
                case RouteOutcome.Unreachable:  return ActionResults.MoveDestinationUnreachable;
                default:                        return ActionResults.MoveDestinationTooFar;
            }

            if (commit)
            {
                MetaTime      now  = model.CurrentTime;
                CharacterPose pose = model.GetPose(character, now);

                List<IntVector2> turningPoints;
                MetaTime         startedAt;
                if (pose.StepFrom != pose.StepTo)
                {
                    // The character was in the middle of a step on its old path,
                    // so we insert that ongoing step as the first step for the new path.
                    // This way, the character carries on smoothly from exactly where it is.

                    List<IntVector2> tiles = RouteFinder.ToTiles(TurningPoints);
                    tiles.Insert(0, pose.StepFrom);
                    turningPoints = RouteFinder.ToTurningPoints(tiles);
                    startedAt     = now - pose.IntoStep;
                }
                else
                {
                    turningPoints = new List<IntVector2>(TurningPoints);
                    startedAt     = now;
                }

                character.Route       = new CharacterRoute(turningPoints, startedAt);
                character.StartFacing = pose.Facing;
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// An operator renames the world, from the LiveOps Dashboard.
    /// </summary>
    [ModelAction(ActionCodes.WorldRename)]
    public class WorldRename : WorldServerAction
    {
        public string Name { get; private set; }

        WorldRename() { }

        public WorldRename(string name)
        {
            Name = name;
        }

        public static MetaActionResult CheckName(string name)
            => !string.IsNullOrEmpty(name) && name.Length <= WorldNameGenerator.MaxNameLength ? MetaActionResult.Success : ActionResults.InvalidWorldName;

        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            MetaActionResult check = CheckName(Name);
            if (!check.IsSuccess)
                return check;

            if (commit)
                model.Name = Name;

            return MetaActionResult.Success;
        }
    }
}
