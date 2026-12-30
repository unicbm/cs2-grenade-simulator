using System.Numerics;

namespace Cs2Grenades;

public static class SmokeCoverage
{
    // Candidate bounds, not a native smoke-density model. The native voxel domain
    // extends 320 u from its base; leave one 20 u cell before that outer boundary.
    public const float MaxDrop = 300;
    public const float LateralReach = 128;

    public static float Distance(Vector3 source, Vector3 target)
    {
        var delta = source - target;
        delta.Z = delta.Z < 0 ? delta.Z : MathF.Max(0, delta.Z - MaxDrop);
        return delta.Length();
    }

    public static bool Connected(IThrowWorld world, Vector3 source, Vector3 target)
    {
        var delta = source - target;
        if (delta.Z > MaxDrop || delta.Z < -LateralReach
            || new Vector2(delta.X, delta.Y).LengthSquared() > LateralReach * LateralReach) return false;
        var from = source + Vector3.UnitZ * 2;
        var to = target + Vector3.UnitZ * 2;
        bool Clear(Vector3 a, Vector3 b) => !world.SmokeSweep(a, b).Hit;
        if (Clear(from, to)) return true;
        var top = new Vector3(from.X, from.Y, MathF.Max(from.Z, to.Z) + 20);
        if (!Clear(from, top)) return false;
        foreach (float radius in new[] { 20f, 40, 80, 120 })
            for (int i = 0; i < 8; i++)
            {
                float angle = i * MathF.Tau / 8;
                var edge = top + new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * radius;
                var bottom = edge with { Z = to.Z };
                if (Clear(top, edge) && Clear(edge, bottom) && Clear(bottom, to)) return true;
            }
        return false;
    }
}
