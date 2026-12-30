using System.Numerics;

namespace Cs2Grenades.Geometry;

public readonly record struct BodyTrace(bool Hit, float Fraction, Float3 End, Float3 Normal);

public sealed partial class Source2MapArena
{
    // Floor clearance avoids classifying the horizontally expanded planning hull as
    // penetrating a sloped floor. It must be deducted from geometric step sweeps.
    private const float NavigationFloorClearance=.75f;
    public BodyTrace TraceBody(Vector3 fromFeet, Vector3 toFeet, bool crouch = false, float margin = 0)
    {
        float halfHeight = crouch ? 27 : 36;
        var extent = new Vector3(16 + margin, 16 + margin, halfHeight - .25f);
        var offset = new Vector3(0, 0, halfHeight + .5f);
        var trace = physicsWorld.TraceAABB(fromFeet + offset, toFeet + offset, extent, "player", detectStartSolid: true);
        float distance = Vector3.Distance(fromFeet, toFeet);
        return new(trace.Hit, trace.Hit ? Math.Clamp(trace.Distance / Math.Max(distance, .001f), 0, 1) : 1,
            Float3.From(trace.Hit ? trace.HitPosition - offset : toFeet), Float3.From(trace.HitNormal));
    }

    public bool BodyFits(Vector3 feet, bool crouch = false, float margin = 0)
    {
        float halfHeight = crouch ? 27 : 36;
        return !physicsWorld.IntersectsAABB(feet + new Vector3(0, 0, halfHeight + .5f),
            new Vector3(16 + margin, 16 + margin, halfHeight - .25f), "player");
    }

    public bool TryGround(Vector3 near, out Vector3 feet, float above = 20, float below = 72)
    {
        var trace = physicsWorld.TraceAABB(near + new Vector3(0,0,above + 1),
            near - new Vector3(0,0,below - 1), new Vector3(16,16,1), "player", detectStartSolid: false);
        // Match PlayerMovement.TraceBBox's SurfaceEpsilon; exact contact can seed an immobile hull.
        feet = new(near.X, near.Y, trace.HitPosition.Z - 1 + .03125f);
        return trace.Hit && trace.HitNormal.Z >= .7f;
    }

    public bool CanWalkBody(Vector3 from, Vector3 to, bool crouch = false, float margin = 1)
    {
        Vector3 delta = to - from;
        int count = Math.Max(1, (int)MathF.Ceiling(new Vector2(delta.X, delta.Y).Length() / 12));
        Vector3 current = from;
        for (int i = 1; i <= count; i++)
        {
            Vector3 point = Vector3.Lerp(from, to, i / (float)count);
            if (!TryGround(new(point.X, point.Y, current.Z), out var next, 18, 64)
                || next.Z - current.Z > 18.1f || !BodyFits(next, crouch, margin)) return false;
            if (TraceBody(current, next, crouch, margin).Hit)
            {
                // A step is up, across, then down. A diagonal cast through a riser incorrectly rejects stairs.
                var up = current + new Vector3(0,0,18-NavigationFloorClearance);
                var across = new Vector3(next.X, next.Y, up.Z);
                if (TraceBody(current, up, crouch, margin).Hit || TraceBody(up, across, crouch, margin).Hit
                    || TraceBody(across, next + new Vector3(0,0,.1f), crouch, margin).Hit) return false;
            }
            current = next;
        }
        return Math.Abs(current.Z - to.Z) <= 18;
    }
}
