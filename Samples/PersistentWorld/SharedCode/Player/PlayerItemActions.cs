using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// For development and testing: gives the player <see cref="Count"/> items of <see cref="Type"/>, in the inventory at home.
    /// </summary>
    [ModelAction(ActionCodes.PlayerDevGrantItems)]
    [DevelopmentOnlyAction]
    public class PlayerDevGrantItems : PlayerAction
    {
        public ItemTypeId Type  { get; private set; }
        public int        Count { get; private set; }

        /// <summary>The most items that one grant can give.</summary>
        public const int MaxGrant = 10_000;

        PlayerDevGrantItems() { }

        public PlayerDevGrantItems(ItemTypeId type, int count)
        {
            Type  = type;
            Count = count;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (Type == null || !player.GameConfig.Items.ContainsKey(Type))
                return ActionResults.UnknownItemType;
            if (Count < 1 || Count > MaxGrant)
                return ActionResults.InvalidItemCount;
            if (!player.Belongings.Inventory.CanAdd(Type, Count))
                return ActionResults.InventoryFull;

            if (commit)
                player.Belongings.Inventory.Add(Type, Count);

            return MetaActionResult.Success;
        }
    }
}
