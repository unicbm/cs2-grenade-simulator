using ValveResourceFormat;
using ValveResourceFormat.IO;
using ValveResourceFormat.Renderer;
using ValveResourceFormat.ResourceTypes;
using ValveResourceFormat.Serialization.KeyValues;

namespace Cs2Grenades.Geometry;

public readonly record struct Float3(float X, float Y, float Z)
{
    public static Float3 From(Vector3 value) => new(value.X, value.Y, value.Z);

    public Vector3 ToVector3() => new(X, Y, Z);
}

public sealed record SpawnPoint(
    int Index,
    string Team,
    string ClassName,
    Float3 FeetPosition,
    Float3 ViewAnglesDegrees)
{
    public int Priority { get; init; }
    public bool Enabled { get; init; } = true;
}


public sealed record MapSummary(string Map, IReadOnlyList<SpawnPoint> SpawnPoints);

public sealed partial class Source2MapArena : IDisposable
{
    private readonly GameFileLoader fileLoader;
    private readonly Rubikon physicsWorld;
    private bool disposed;
    public MapSummary Summary { get; }
    public string MapName => Summary.Map;

    public Source2MapArena(string gameRoot, string mapName, int collisionProbeCount = 0)
    {
        var map = NormalizeMapName(mapName);
        var (baseVpk, mapVpk) = Cs2AssetLocator.ResolveVpks(gameRoot, map);
        fileLoader = new GameFileLoader(null, null);
        try
        {
            fileLoader.AddDiskPathToSearch(gameRoot);
            fileLoader.AddPackageToSearch(mapVpk);
            fileLoader.AddPackageToSearch(baseVpk);
            physicsWorld = LoadPhysicsWorld(fileLoader, map);
            Summary = new(map, LoadSpawnPoints(fileLoader, map));
        }
        catch
        {
            fileLoader.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        fileLoader.Dispose();
    }

    public IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> MapTriangles()
    {
        foreach (var mesh in physicsWorld.Meshes)
        {
            if (!CollidesWithPlayer(mesh.InteractAs, mesh.InteractExclude)) continue;
            var v = mesh.VertexPositions;
            foreach (var t in mesh.Triangles)
                yield return (v[t.X], v[t.Y], v[t.Z]);
        }
        foreach (var hull in physicsWorld.Hulls)
        {
            if (!CollidesWithPlayer(hull.InteractAs, hull.InteractExclude)) continue;
            var v = hull.VertexPositions;
            foreach (var edge in hull.FaceEdgeIndices)
            {
                var face = ReadFaceVertices(hull.HalfEdges, edge);
                for (int i = 1; i + 1 < face.Count; i++)
                    yield return (v[face[0]], v[face[i]], v[face[i + 1]]);
            }
        }
    }

    private static bool CollidesWithPlayer(string[] interactAs, string[] interactExclude)
    {
        if (interactExclude.Contains("player", StringComparer.Ordinal))
        {
            return false;
        }

        return interactAs.Length == 0
            || interactAs.Contains("playerclip", StringComparer.Ordinal)
            || interactAs.Contains("passbullets", StringComparer.Ordinal)
            || interactAs.Contains("window", StringComparer.Ordinal);
    }

    private static List<int> ReadFaceVertices(
        IReadOnlyList<ValveResourceFormat.ResourceTypes.RubikonPhysics.Shapes.Hull.HalfEdge> edges,
        int firstEdge)
    {
        var vertices = new List<int>(8);
        var edgeIndex = firstEdge;
        do
        {
            if ((uint)edgeIndex >= (uint)edges.Count || vertices.Count > edges.Count)
            {
                throw new InvalidDataException("Rubikon hull contains an invalid half-edge loop.");
            }

            var edge = edges[edgeIndex];
            vertices.Add(edge.Origin);
            edgeIndex = edge.Next;
        }
        while (edgeIndex != firstEdge);

        return vertices;
    }

    private static string NormalizeMapName(string mapName)
    {
        var normalized = Path.GetFileNameWithoutExtension(mapName.Trim());
        if (string.IsNullOrWhiteSpace(normalized) || normalized.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Map name is invalid.", nameof(mapName));
        }

        return normalized;
    }

    private static bool IsFinite(Vector3 value)
        => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    internal static Rubikon LoadPhysicsWorld(GameFileLoader loader, string mapName)
    {
        var modelPath = $"maps/{mapName}/world_physics.vmdl_c";
        using (var modelResource = loader.LoadFile(modelPath))
        {
            var embeddedPhysics = (PhysAggregateData?)modelResource?.GetBlockByType(BlockType.PHYS);
            if (embeddedPhysics is { Parts.Length: > 0 })
            {
                return new Rubikon(embeddedPhysics);
            }
        }

        var physicsPath = $"maps/{mapName}/world_physics.vphys_c";
        using var physicsResource = loader.LoadFile(physicsPath);
        if (physicsResource?.DataBlock is not PhysAggregateData physics || physics.Parts.Length == 0)
        {
            throw new InvalidDataException(
                $"Map '{mapName}' did not expose usable world physics at '{modelPath}' or '{physicsPath}'.");
        }

        return new Rubikon(physics);
    }

    internal static IReadOnlyList<SpawnPoint> LoadSpawnPoints(GameFileLoader loader, string mapName)
    {
        var worldPath = $"maps/{mapName}/world.vwrld_c";
        using var worldResource = loader.LoadFile(worldPath);
        if (worldResource?.DataBlock is not ValveResourceFormat.ResourceTypes.World world)
        {
            throw new InvalidDataException($"Map '{mapName}' did not expose its world resource at '{worldPath}'.");
        }

        var points = new List<SpawnPoint>();
        foreach (var lumpName in world.GetEntityLumpNames())
        {
            using var lumpResource = loader.LoadFileCompiled(lumpName);
            if (lumpResource?.DataBlock is not EntityLump lump)
            {
                continue;
            }

            foreach (var entity in lump.GetEntities())
            {
                var className = entity.GetStringProperty("classname");
                var team = className switch
                {
                    "info_player_counterterrorist" => "ct",
                    "info_player_terrorist" => "t",
                    _ => null,
                };

                if (team is null)
                {
                    continue;
                }

                var transform = EntityTransformHelper.ToTransformationMatrix(entity);
                points.Add(new SpawnPoint(
                    points.Count,
                    team,
                    className!,
                    Float3.From(transform.Translation),
                    Float3.From(entity.GetVector3Property("angles")))
                {
                    Priority = entity.GetInt32Property("priority"),
                    Enabled = entity.GetInt32Property("enabled", 1) != 0,
                });
            }
        }

        if (points.Count == 0)
        {
            throw new InvalidDataException($"Map '{mapName}' did not contain CT or T player spawns.");
        }

        return points;
    }

}
