namespace WebClient.Components.Map;

/// <summary>
/// One crop growing on a tile, for <see cref="WorldMapView"/> to draw.
/// The map only draws the crop; what may be done with it is decided outside the map.
/// </summary>
/// <param name="X">The x coordinate of the tile the crop grows on.</param>
/// <param name="Y">The y coordinate of the tile the crop grows on.</param>
/// <param name="Icon">
/// The emoji of the crop's produce (<see cref="Items.ItemIconRef.Emoji"/>).
/// If the crop has no art, the emoji is drawn on it once it is ripe.
/// </param>
/// <param name="Art">The crop's art in the clearing art pack (<see cref="Game.Logic.CropInfo.Art"/>), or empty for none.</param>
/// <param name="Stage">How far the crop has grown, from 0 just after planting (<see cref="Game.Logic.Crop.StageAt"/>).</param>
/// <param name="IsRipe">Whether the crop is ripe. A ripe crop is drawn with its ripe sprite.</param>
/// <param name="IsMine">Whether the crop is on the player's own allotment.</param>
/// <param name="IsHighlighted">
/// Whether the player may harvest the crop from where they stand. A highlighted crop is drawn with a ring on the ground under it.
/// </param>
public sealed record MapCrop(int X, int Y, string Icon, string Art, int Stage, bool IsRipe, bool IsMine, bool IsHighlighted);
