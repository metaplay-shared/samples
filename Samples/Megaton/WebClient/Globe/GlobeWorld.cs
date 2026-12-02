using System.Runtime.InteropServices;
using Game.ClientCore;

namespace WebClient.Globe;

/// <summary>
/// The baked globe as the JavaScript renderer takes it (<c>setWorld</c> in <c>globe.js</c>). Blazor's interop
/// serializes it through its public properties. The interop passes a byte array to JavaScript as bytes, not as JSON,
/// so each position and colour buffer is a byte array of 32-bit floats, which the renderer reads back as floats.
/// </summary>
public sealed class GlobeWorld
{
    public sealed class City
    {
        public int Id { get; set; }
        public int BlocId { get; set; }
        public string Name { get; set; } = "";
        /// <summary>x, y, z on the globe's surface.</summary>
        public float[] Position { get; set; } = Array.Empty<float>();
    }

    /// <summary>
    /// The fill vertices from <see cref="Start"/> up to <see cref="Start"/> + <see cref="Count"/> belong to one bloc.
    /// </summary>
    public sealed class FillGroup
    {
        public int BlocId { get; set; }
        public int Start { get; set; }
        public int Count { get; set; }
    }

    /// <summary>Each bloc's colour as "#rrggbb", indexed by bloc id.</summary>
    public string[] BlocColorsHex { get; set; } = Array.Empty<string>();
    public City[] Cities { get; set; } = Array.Empty<City>();
    public byte[] FillPositions { get; set; } = Array.Empty<byte>();
    public FillGroup[] FillGroups { get; set; } = Array.Empty<FillGroup>();
    public byte[] FrontierPositions { get; set; } = Array.Empty<byte>();
    public byte[] CoastlinePositions { get; set; } = Array.Empty<byte>();
    public byte[] CoastlineColors { get; set; } = Array.Empty<byte>();
    public byte[] GridPositions { get; set; } = Array.Empty<byte>();

    public static GlobeWorld Create(WorldData world) => new GlobeWorld
    {
        // A bloc's id is its index.
        BlocColorsHex      = world.Blocs.OrderBy(bloc => bloc.Id).Select(bloc => bloc.ColorHex).ToArray(),
        Cities             = world.Cities.Select(city => new City { Id = city.Id, BlocId = city.BlocId, Name = city.Name, Position = new[] { city.X, city.Y, city.Z } }).ToArray(),
        FillPositions      = ToBytes(world.FillPositions),
        FillGroups         = world.FillGroups.Select(group => new FillGroup { BlocId = group.BlocId, Start = group.StartVertex, Count = group.VertexCount }).ToArray(),
        FrontierPositions  = ToBytes(world.FrontierPositions),
        CoastlinePositions = ToBytes(world.CoastlinePositions),
        CoastlineColors    = ToBytes(world.CoastlineColors),
        GridPositions      = ToBytes(world.GridPositions),
    };

    // WebAssembly is little-endian, which is the byte order a JavaScript Float32Array reads there.
    static byte[] ToBytes(float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
}
