using Game.Logic;
using Metaplay.Unity.DefaultIntegration;

namespace Game.UnityClient
{
    /// <summary>
    /// The Metaplay client, typed to this game's <see cref="PlayerModel"/>.
    /// </summary>
    public class MetaplayClient : MetaplayClientBase<PlayerModel>
    {
    }
}
