using ValveResourceFormat.NavMesh;

namespace Cs2Grenades.Geometry;

public sealed partial class Source2MapArena
{
    private Vector3[]? reverseOrigins;

    // Cache only this arena's candidate positions. Each throw still checks the player hull.
    public IReadOnlyList<Vector3> ReverseOrigins() => reverseOrigins ??= ReadReverseOrigins();

    private Vector3[] ReadReverseOrigins()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var spawns = Summary.SpawnPoints.Where(s => s.Enabled).Select(s => s.FeetPosition.ToVector3()).ToArray();
        using var stream = fileLoader.GetFileStream($"maps/{Summary.Map}.nav");
        if (stream is null) return spawns;
        var mesh = new NavMeshFile();
        mesh.Read(stream);
        var areas = mesh.GetHullAreas(0)?.Where(a => a.Corners.Length >= 3).ToDictionary(a => a.AreaId);
        if (areas is not { Count: > 0 }) return spawns;
        var centers = areas.ToDictionary(p => p.Key, p =>
            p.Value.Corners.Aggregate(Vector3.Zero, (sum, point) => sum + point) / p.Value.Corners.Length);

        // Ignore disconnected decorative islands. Follow outgoing edges, including drops.
        var queue = new Queue<uint>(spawns.Select(p => centers.MinBy(c => Vector3.DistanceSquared(c.Value, p)).Key));
        var visited = new HashSet<uint>();
        var candidates = spawns.ToList();
        while (queue.TryDequeue(out uint id))
        {
            if (!visited.Add(id) || !areas.TryGetValue(id, out var area)) continue;
            candidates.Add(centers[id]);
            foreach (var edge in area.Connections)
                foreach (var link in edge) queue.Enqueue(link.AreaId);
        }
        return candidates.ToArray();
    }
}
