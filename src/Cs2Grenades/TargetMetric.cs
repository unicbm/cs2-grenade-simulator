using System.Numerics;

namespace Cs2Grenades;

public sealed class TargetMetric(SolveRequest request, IThrowWorld world)
{
    readonly TargetArea? area = request.TargetPolygon.Length > 0 ? new(request.TargetPolygon) : null;
    public float Distance(Vector3 p) => area?.Distance(p) ?? Vector3.Distance(p, request.B.ToVector3());
    Vector3 SmokeTarget(Vector3 p) => area?.ClosestHorizontalPoint(p) ?? request.B.ToVector3();
    public float ProposalDistance(Vector3 p) => request.TargetMode == "smoke" ? SmokeCoverage.Distance(p, SmokeTarget(p)) : Distance(p);
    public float Error(Flight flight)
    {
        if (!flight.Detonated || (request.RequireMolotovContact && flight.EndReason != "slope_contact_proxy"))
            return float.PositiveInfinity;
        if (request.TargetMode == "smoke")
        {
            var target = SmokeTarget(flight.Position);
            float distance = SmokeCoverage.Distance(flight.Position, target);
            if (distance > request.TargetRadius) return distance;
            return SmokeCoverage.Connected(world, flight.Position, target) ? distance
                : request.TargetRadius + 1 + Vector3.Distance(flight.Position, target);
        }
        if (request.TargetMode != "fire") return Distance(flight.Position);
        float direct = Distance(flight.Position);
        if (direct > 150 + request.TargetRadius) return direct - 150;
        return TraceSpread(flight.Position, direct, null);
    }

    public Vector3[] Spread(Vector3 ignition)
    {
        List<Vector3> points = [ignition];
        TraceSpread(ignition, 0, points);
        return points.ToArray();
    }

    float TraceSpread(Vector3 ignition, float best, List<Vector3>? points)
    {
        var target = area?.ClosestPoint(ignition) ?? request.B.ToVector3();
        float bearing = MathF.Atan2(target.Y - ignition.Y, target.X - ignition.X);
        for (int ray = 0; ray < 9; ray++)
        {
            float angle = ray == 0 ? bearing : (ray - 1) * MathF.Tau / 8;
            var direction = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
            float range = ray == 0 ? MathF.Min(150, new Vector2(target.X - ignition.X, target.Y - ignition.Y).Length()) : 150;
            int steps = Math.Max(1, (int)MathF.Ceiling(range / 14));
            Vector3 Sample(int i) => ignition + direction * (range * i / steps);
            int last = steps;
            if (points is null && area is null && request.EndpointOnly)
            {
                // Online point queries use vertical static-map probes, so XY bounds the 3D miss.
                // Keep the whole connected prefix through the last potentially better cell.
                while (last > 0)
                {
                    var p = Sample(last) with { Z = target.Z };
                    if (Vector3.Distance(p, target) <= best) break;
                    last--;
                }
            }
            var previous = ignition;
            for (int i = 1; i <= last; i++)
            {
                var xy = Sample(i);
                var floor = world.Sweep(new(xy.X, xy.Y, previous.Z + 18), new(xy.X, xy.Y, previous.Z - 20), .05f);
                if (!floor.Hit || floor.StartSolid || floor.Normal.Z < .7f) break;
                var next = floor.End + Vector3.UnitZ * 2;
                if (world.Sweep(previous + Vector3.UnitZ * 15, next + Vector3.UnitZ * 15, .1f).Hit) break;
                if (points is null) best = MathF.Min(best, Distance(next));
                else points.Add(next);
                previous = next;
            }
        }
        return best;
    }
}
