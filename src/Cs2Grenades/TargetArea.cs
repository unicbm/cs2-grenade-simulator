using System.Numerics;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed class TargetArea
{
    readonly (Vector3 A, Vector3 B, Vector3 C)[] triangles;
    public Vector3 Center { get; }

    public TargetArea(Float3[] polygon)
    {
        if (polygon.Length < 3) throw new ArgumentException("区域至少需要 3 个点");
        var points = polygon.Select(p => p.ToVector3()).ToArray();
        Center = points.Aggregate(Vector3.Zero, (a, b) => a + b) / points.Length;
        float Cross(Vector3 a, Vector3 b, Vector3 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        float area = points.Select((p, i) => p.X * points[(i + 1) % points.Length].Y - p.Y * points[(i + 1) % points.Length].X).Sum();
        if (MathF.Abs(area) < 1) throw new ArgumentException("区域面积太小");
        for (int i = 0; i < points.Length; i++)
            for (int j = i + 2; j < points.Length; j++)
            {
                if ((j + 1) % points.Length == i) continue;
                var a = points[i]; var b = points[(i + 1) % points.Length];
                var c = points[j]; var d = points[(j + 1) % points.Length];
                if (Cross(a, b, c) * Cross(a, b, d) <= 0 && Cross(c, d, a) * Cross(c, d, b) <= 0
                    && MathF.Max(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)) <= MathF.Min(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X))
                    && MathF.Max(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y)) <= MathF.Min(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y)))
                    throw new ArgumentException("区域边界不能交叉");
            }
        var indices = Enumerable.Range(0, points.Length).ToList();
        if (area < 0) indices.Reverse();
        List<(Vector3, Vector3, Vector3)> result = [];
        while (indices.Count > 3)
        {
            bool clipped = false;
            for (int i = 0; i < indices.Count; i++)
            {
                int ai = indices[(i + indices.Count - 1) % indices.Count], bi = indices[i], ci = indices[(i + 1) % indices.Count];
                var a = points[ai]; var b = points[bi]; var c = points[ci];
                if (Cross(a, b, c) <= .001f) continue;
                if (indices.Any(k => k != ai && k != bi && k != ci && Cross(a, b, points[k]) >= 0 && Cross(b, c, points[k]) >= 0 && Cross(c, a, points[k]) >= 0)) continue;
                result.Add((a, b, c)); indices.RemoveAt(i); clipped = true; break;
            }
            if (!clipped) throw new ArgumentException("区域边界无效");
        }
        result.Add((points[indices[0]], points[indices[1]], points[indices[2]]));
        triangles = result.ToArray();
    }

    public float Distance(Vector3 point) => MathF.Sqrt(triangles.Min(t => Vector3.DistanceSquared(point, Closest(point, t.A, t.B, t.C))));
    public Vector3 ClosestPoint(Vector3 point) => triangles.Select(t => Closest(point, t.A, t.B, t.C)).MinBy(p => Vector3.DistanceSquared(p, point));
    public Vector3 ClosestHorizontalPoint(Vector3 point)
    {
        return triangles.Select(t => {
            var a = t.A with { Z = 0 }; var b = t.B with { Z = 0 }; var c = t.C with { Z = 0 };
            var p = Closest(point with { Z = 0 }, a, b, c);
            var normal = Vector3.Cross(t.B - t.A, t.C - t.A);
            return p with { Z = t.A.Z - (normal.X * (p.X - t.A.X) + normal.Y * (p.Y - t.A.Y)) / normal.Z };
        }).MinBy(p => Vector2.DistanceSquared(new(p.X, p.Y), new(point.X, point.Y)));
    }
    public Vector3 Seed(int index) { var t = triangles[index % triangles.Length]; return (t.A + t.B + t.C) / 3; }

    static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a; var ac = c - a; var ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
        return a + (ab * vb + ac * vc) / (va + vb + vc);
    }
}
