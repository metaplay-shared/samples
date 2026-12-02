namespace Game.Logic
{
    /// <summary>
    /// Hooks the server-side PlayerActor can implement to react to player actions. Add methods as your game needs them.
    /// </summary>
    public interface IPlayerModelServerListener
    {
    }

    /// <summary>
    /// Hooks the client can implement to react to model changes (typically to re-render the UI).
    /// </summary>
    public interface IPlayerModelClientListener
    {
    }

    public class EmptyPlayerModelServerListener : IPlayerModelServerListener
    {
        public static readonly EmptyPlayerModelServerListener Instance = new EmptyPlayerModelServerListener();
    }

    public class EmptyPlayerModelClientListener : IPlayerModelClientListener
    {
        public static readonly EmptyPlayerModelClientListener Instance = new EmptyPlayerModelClientListener();
    }
}
