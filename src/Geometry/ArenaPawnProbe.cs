using System.Numerics;
using ValveResourceFormat.Renderer;

namespace Cs2Grenades.Geometry;

public sealed partial class Source2MapArena
{
    public ProjectileTrace TracePawn(Vector3 fromFeet, Vector3 toFeet, bool ducked, float floorClearance = 0)
    {
        float halfHeight = ducked ? 27 : 36;
        // Keep the same head clearance while omitting a ground/step band for contact queries.
        if (floorClearance < 0 || floorClearance >= halfHeight * 2 || !float.IsFinite(floorClearance)) throw new ArgumentOutOfRangeException(nameof(floorClearance));
        var offset = new Vector3(0, 0, halfHeight + floorClearance * .5f);
        var extent = new Vector3(16, 16, halfHeight - floorClearance * .5f);
        float distance = Vector3.Distance(fromFeet, toFeet);
        if (distance < Rubikon.Epsilon)
        {
            bool solid = physicsWorld.IntersectsOrContainsAABB(fromFeet + offset, extent, "player");
            return new(solid, solid, solid ? 0 : 1, fromFeet, Vector3.Zero);
        }
        var hit = physicsWorld.TraceAABB(fromFeet + offset, toFeet + offset, extent, "player",
            detectStartSolid: true);
        return new(hit.Hit, hit.StartSolid, hit.Hit ? Math.Clamp(hit.Distance / distance, 0, 1) : 1,
            hit.Hit ? hit.HitPosition - offset : toFeet, hit.HitNormal);
    }

    public bool TryPawnGround(Vector3 near, bool ducked, out Vector3 feet, float above = 18, float below = 72)
    {
        return TryGround(near, out feet, above, below) && !TracePawn(feet, feet, ducked).StartSolid;
    }

    private Rubikon? topologyWorld;
    public float GroundTopologySample(int x, int y, int top, int bottom)
    {
        if (topologyWorld is null)
        {
            var world = LoadPhysicsWorld(fileLoader, Summary.Map);
            static bool Include(string[] tags) => tags.Length == 0 || tags.Contains("playerclip") || tags.Contains("passbullets");
            for (int i = 0; i < world.Meshes.Length; i++)
                world.Meshes[i] = world.Meshes[i] with { InteractAs = Include(world.Meshes[i].InteractAs) ? [] : ["excluded"] };
            for (int i = 0; i < world.Hulls.Length; i++)
                world.Hulls[i] = world.Hulls[i] with { InteractAs = Include(world.Hulls[i].InteractAs) ? [] : ["excluded"] };
            topologyWorld = world;
        }
        var hit = topologyWorld.TraceAABB(new(x, y, top), new(x, y, bottom), new Vector3(3.99f, 3.99f, 0),
            Rubikon.DefaultGeometry, detectStartSolid: true, contactOffset: .03125f);
        return hit.Hit && !hit.StartSolid && hit.HitNormal.Z > .7f ? MathF.Floor(hit.HitPosition.Z * 10) / 10 : float.NaN;
    }
}
