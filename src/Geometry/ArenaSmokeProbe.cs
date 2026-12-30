using System.Numerics;
using ValveResourceFormat.Renderer;

namespace Cs2Grenades.Geometry;

public sealed partial class Source2MapArena
{
    private Rubikon? smokeWorld;
    private readonly object smokeWorldGate = new();

    private Rubikon StaticSmokeWorld
    {
        get
        {
            if (Volatile.Read(ref smokeWorld) is { } ready) return ready;
            lock (smokeWorldGate)
            {
                if (smokeWorld is not null) return smokeWorld;
                var world = LoadPhysicsWorld(fileLoader, Summary.Map);
                static bool Include(string[] tags) => tags.Length == 0 || tags.Contains("window") || tags.Contains("passbullets");
                for (int i = 0; i < world.Meshes.Length; i++)
                    world.Meshes[i] = world.Meshes[i] with { InteractAs = Include(world.Meshes[i].InteractAs) ? [] : ["excluded"] };
                for (int i = 0; i < world.Hulls.Length; i++)
                    world.Hulls[i] = world.Hulls[i] with { InteractAs = Include(world.Hulls[i].InteractAs) ? [] : ["excluded"] };
                Volatile.Write(ref smokeWorld, world);
                return world;
            }
        }
    }

    public ProjectileTrace TraceSmokeSpace(Vector3 from, Vector3 to, float halfExtent = .5f)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!IsFinite(from) || !IsFinite(to) || !float.IsFinite(halfExtent) || halfExtent < 0) throw new ArgumentException("Invalid smoke space query");
        var world = StaticSmokeWorld;
        float distance = Vector3.Distance(from, to);
        if (distance < Rubikon.Epsilon)
        {
            bool solid = world.IntersectsOrContainsAABB(from, new Vector3(halfExtent), Rubikon.DefaultGeometry);
            return new(solid, solid, solid ? 0 : 1, from, Vector3.Zero);
        }
        var hit = world.TraceAABB(from, to, new Vector3(halfExtent), Rubikon.DefaultGeometry, detectStartSolid: true);
        if (!hit.IsValid) throw new InvalidDataException("Invalid smoke space query result");
        return new(hit.Hit, hit.StartSolid, hit.Hit ? Math.Clamp(hit.Distance / distance, 0, 1) : 1,
            hit.Hit ? hit.HitPosition : to, hit.HitNormal);
    }
}
