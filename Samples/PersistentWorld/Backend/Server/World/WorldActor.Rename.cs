using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Server.MultiplayerEntity.InternalMessages;
using System.Threading.Tasks;
using static System.FormattableString;

namespace Game.Server.World
{
    /// <summary>
    /// Asks a world to rename itself, for an operator on the LiveOps Dashboard.
    /// The ask starts the world if it isn't running.
    /// The world answers with <see cref="InternalWorldRenameResponse"/>, once it has saved the new name.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldRenameRequest, MessageDirection.ServerInternal)]
    public class InternalWorldRenameRequest : EntityAskRequest<InternalWorldRenameResponse>
    {
        /// <summary>The new name, which the admin API has already trimmed and checked.</summary>
        public string Name { get; private set; }

        InternalWorldRenameRequest() { }

        public InternalWorldRenameRequest(string name)
        {
            Name = name;
        }
    }

    /// <summary>The world's answer to <see cref="InternalWorldRenameRequest"/>.</summary>
    [MetaMessage(MessageCodes.InternalWorldRenameResponse, MessageDirection.ServerInternal)]
    public class InternalWorldRenameResponse : EntityAskResponse
    {
        /// <summary>The world's name before the request.</summary>
        public string OldName { get; private set; }

        /// <summary>Why the world refused the new name, or null if it took it.</summary>
        public string Refusal { get; private set; }

        InternalWorldRenameResponse() { }

        public InternalWorldRenameResponse(string oldName, string refusal)
        {
            OldName = oldName;
            Refusal = refusal;
        }
    }

    public sealed partial class WorldActor
    {
        /// <summary>
        /// Renames the world, for an operator on the LiveOps Dashboard (<see cref="WorldRename"/>), and answers once the new name is saved.
        /// </summary>
        [EntityAskHandler]
        async Task<InternalWorldRenameResponse> HandleInternalWorldRenameRequest(InternalWorldRenameRequest request)
        {
            // A row that was created but never set up isn't a world, so it can't be renamed.
            if (Model == null)
                throw new InternalEntityAskNotSetUpRefusal();

            string oldName = Model.Name;
            // A name that the world already has changes nothing, and isn't saved.
            if (request.Name == oldName)
                return new InternalWorldRenameResponse(oldName, refusal: null);

            // The SDK only logs a warning when a server action fails, so the name is checked here first, with the action's own check.
            if (!WorldRename.CheckName(request.Name).IsSuccess)
                return new InternalWorldRenameResponse(oldName, Invariant($"A world's name must have from 1 to {WorldNameGenerator.MaxNameLength} characters."));

            _log.Info("An operator renamed the world from '{OldName}' to '{NewName}'", oldName, request.Name);
            ExecuteAction(new WorldRename(request.Name));
            // The save writes the new name into both the saved state and the name column of the world's row, so the world lists, which
            // are read from the rows, show the new name from their first read after the operator's request returns.
            await PersistStateIntermediate();
            return new InternalWorldRenameResponse(oldName, refusal: null);
        }
    }
}
