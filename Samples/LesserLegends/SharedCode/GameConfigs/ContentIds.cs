using Metaplay.Core;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>Identifies a playable hero (an Epithet), such as <c>thessa</c>.</summary>
    [MetaSerializable] public class HeroId : StringId<HeroId> { }

    /// <summary>
    /// Identifies one version of an ability card. A base card and each of its upgrades are separate rows with
    /// separate ids, so a deck names exactly the text that will be played.
    /// </summary>
    [MetaSerializable] public class CardId : StringId<CardId> { }

    /// <summary>Identifies a Deed: a passive bonus a hero unlocks by level and equips for every battle.</summary>
    [MetaSerializable] public class DeedId : StringId<DeedId> { }

    /// <summary>Identifies an enemy type, such as <c>guard</c>.</summary>
    [MetaSerializable] public class EnemyId : StringId<EnemyId> { }

    /// <summary>Identifies an island: one map with its wave schedule and score thresholds.</summary>
    [MetaSerializable] public class IslandId : StringId<IslandId> { }
}
