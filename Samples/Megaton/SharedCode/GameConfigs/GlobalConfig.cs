using Metaplay.Core.Config;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Global game configuration values (singleton settings, not item libraries). Built from
    /// <c>GameConfigSource/Global.csv</c>, which is written as <c>Member,Value</c> rows rather than as a table.
    /// <para>
    /// Currently empty. Add game-wide tunables here as the game grows. A value belongs here when a designer
    /// could reasonably want it different and there is exactly one of it; anything with an id per row belongs
    /// in a library.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class GlobalConfig : GameConfigKeyValue<GlobalConfig>
    {
    }
}
