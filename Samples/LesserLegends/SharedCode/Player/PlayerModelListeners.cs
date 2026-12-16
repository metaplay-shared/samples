namespace Game.Logic
{
    /// <summary>Server-side hooks of the player model.</summary>
    public interface IPlayerModelServerListener
    {
        /// <summary>What the Sea Chart shows of the player changed: the selected hero or its level.</summary>
        void OnShipChanged() { }
    }

    public class EmptyPlayerModelServerListener : IPlayerModelServerListener
    {
        public static readonly EmptyPlayerModelServerListener Instance = new EmptyPlayerModelServerListener();
    }

    /// <summary>Client-side hooks of the player model. The web client repaints from these.</summary>
    public interface IPlayerModelClientListener
    {
        /// <summary>Hero progress, the deck, a selection or the battle pointer changed.</summary>
        void OnPlayerChanged();
        /// <summary>A battle's result was recorded on the account.</summary>
        void OnBattleRecorded(BattleRecord record);
    }

    public class EmptyPlayerModelClientListener : IPlayerModelClientListener
    {
        public static readonly EmptyPlayerModelClientListener Instance = new EmptyPlayerModelClientListener();

        public void OnPlayerChanged() { }
        public void OnBattleRecorded(BattleRecord record) { }
    }
}
