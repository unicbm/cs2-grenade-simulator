using System.Numerics;
using ValveResourceFormat.Renderer;

namespace Cs2Grenades.Geometry;

public readonly record struct ProjectileTrace(bool Hit, bool StartSolid, float Fraction, Vector3 End, Vector3 Normal);

public sealed partial class Source2MapArena
{
    private Rubikon? projectileWorld;

    // Separate static-world proxy: never feed playerclip to a grenade query. This is NOT
    // the native 0x200003001 filter ABI. Entity breakables are absent from world_physics;
    // static window-tagged geometry remains solid.
    // Remap tags in an independently loaded world; do not mutate the player world's tags.
    private Rubikon StaticProjectileWorld
    {
        get
        {
            if (projectileWorld is not null) return projectileWorld;
            var world = LoadPhysicsWorld(fileLoader, Summary.Map);
            static bool Include(string[] tags, string[] exclude) => !exclude.Contains("grenade") && !exclude.Contains("csgo_thrown_grenade")
                && (tags.Length == 0 || tags.Contains("window") || tags.Contains("passbullets")
                    || tags.Contains("csgo_grenadeclip"));
            for (int i = 0; i < world.Meshes.Length; i++)
            {
                var mesh = world.Meshes[i];
                world.Meshes[i] = mesh with { InteractAs = Include(mesh.InteractAs, mesh.InteractExclude) ? [] : ["excluded"] };
            }
            for (int i = 0; i < world.Hulls.Length; i++)
            {
                var hull = world.Hulls[i];
                world.Hulls[i] = hull with { InteractAs = Include(hull.InteractAs, hull.InteractExclude) ? [] : ["excluded"] };
            }
            return projectileWorld = world;
        }
    }

    public ProjectileTrace TraceStaticProjectile(Vector3 from, Vector3 to, float halfExtent = 2f, float contactOffset = 0)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!IsFinite(from) || !IsFinite(to) || !float.IsFinite(halfExtent) || halfExtent <= 0
            || !float.IsFinite(contactOffset) || contactOffset < 0 || contactOffset > 1)
            throw new ArgumentException("Invalid projectile sweep");
        var world = StaticProjectileWorld;
        float length = Vector3.Distance(from, to);
        if (length < Rubikon.Epsilon)
        {
            bool solid = world.IntersectsOrContainsAABB(from, new Vector3(halfExtent), Rubikon.DefaultGeometry);
            return new(solid, solid, solid ? 0 : 1, from, Vector3.Zero);
        }
        var hit = world.TraceAABB(from, to, new Vector3(halfExtent), Rubikon.DefaultGeometry, detectStartSolid: true,
            contactOffset: contactOffset);
        if (!hit.IsValid) throw new InvalidDataException("Invalid projectile sweep result");
        return new(hit.Hit, hit.StartSolid, hit.Hit ? Math.Clamp(hit.Distance / length, 0, 1) : 1,
            hit.Hit ? hit.HitPosition : to, hit.HitNormal);
    }

    public bool IsProjectileRegionEmpty(Vector3 min, Vector3 max, float padding)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var center = min + (max - min) * .5f;
        var extent = Vector3.Max(Vector3.Abs(min - center), Vector3.Abs(max - center)) + new Vector3(padding);
        return !StaticProjectileWorld.IntersectsOrContainsAABB(center, extent, Rubikon.DefaultGeometry);
    }
}
