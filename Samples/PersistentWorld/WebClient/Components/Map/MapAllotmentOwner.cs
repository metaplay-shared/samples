using Game.Logic;

namespace WebClient.Components.Map;

/// <summary>
/// One allotment that has an owner, for <see cref="WorldMapView"/> to mark with a sign that has the owner's name on it.
/// The player's own allotment also gets a highlighted edge.
/// Vacant allotments aren't listed.
/// </summary>
/// <param name="Allotment">The allotment. The map also publishes its label for tests and tools, together with the rest.</param>
/// <param name="OwnerName">The owner's name, shown on the sign's tag.</param>
/// <param name="IsMine">
/// Whether the player owns the allotment. If so, the allotment is tinted and has a bright edge, and the owner's name on its sign is in
/// the accent colour, like the player's own name tag.
/// </param>
public sealed record MapAllotmentOwner(AllotmentId Allotment, string OwnerName, bool IsMine);
