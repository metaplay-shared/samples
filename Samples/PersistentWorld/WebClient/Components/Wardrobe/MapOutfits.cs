using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Serialization;
using WebClient.Components.Map;

namespace WebClient.Components.Wardrobe;

/// <summary>
/// Works out what each character on the map wears, as the map takes it (<see cref="MapOutfit"/>, the art pack's slot and garment ids),
/// from the characters' outfits in the world's model and the world's config.
/// The world view asks on every refresh, so each character's answer is cached, and worked out again only when the character's
/// outfit or the config changes. An unchanged outfit costs a comparison and no allocation.
/// </summary>
public sealed class MapOutfits
{
    readonly Dictionary<EntityId, (Outfit Seen, MapOutfit? Map)> _byPlayer = new Dictionary<EntityId, (Outfit, MapOutfit?)>();
    SharedGameConfig? _config;

    /// <summary>
    /// Returns what <paramref name="character"/> wears, or null for the plain base character.
    /// <paramref name="config"/> and <paramref name="logicVersion"/> are the world model's.
    /// </summary>
    public MapOutfit? For(WorldCharacter character, SharedGameConfig config, int logicVersion)
    {
        if (!ReferenceEquals(config, _config))
        {
            _config = config;
            _byPlayer.Clear();
        }
        if (_byPlayer.TryGetValue(character.PlayerId, out (Outfit Seen, MapOutfit? Map) known) && Outfit.SameGarments(known.Seen, character.Outfit))
            return known.Map;

        MapOutfit? map = ToMap(character.Outfit, config);
        _byPlayer[character.PlayerId] = (MetaSerialization.CloneTagged(character.Outfit, MetaSerializationFlags.IncludeAll, logicVersion, config), map);
        return map;
    }

    /// <summary>
    /// Forgets the characters that are no longer in <paramref name="world"/>, so that the cache doesn't grow with everyone who ever
    /// visited.
    /// </summary>
    public void ForgetAbsent(WorldModel world)
    {
        if (_byPlayer.Count <= world.Characters.Count)
            return;
        foreach (EntityId playerId in _byPlayer.Keys.Where(id => !world.Characters.ContainsKey(id)).ToList())
            _byPlayer.Remove(playerId);
    }

    /// <summary>
    /// Returns the map's form of <paramref name="outfit"/>, with <paramref name="config"/>'s art, or null if nothing known is worn.
    /// </summary>
    public static MapOutfit? ToMap(Outfit outfit, SharedGameConfig? config)
    {
        string key = OutfitKeys.Of(outfit, config);
        return key.Length == 0 ? null : new MapOutfit(key);
    }
}
