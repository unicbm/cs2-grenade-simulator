using System.Numerics;
using System.Text.Json;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public sealed class SmokeCoverageTests
{
    sealed class World(float ledgeHalfWidth = 0) : IThrowWorld
    {
        public ProjectileTrace Sweep(Vector3 from, Vector3 to, float radius)
        {
            float z = radius;
            if (ledgeHalfWidth > 0 && (from.Z - 160) * (to.Z - 160) < 0)
            {
                float t = (from.Z - 160) / (from.Z - to.Z);
                var hit = Vector3.Lerp(from, to, t);
                if (MathF.Abs(hit.X) < ledgeHalfWidth && MathF.Abs(hit.Y) < ledgeHalfWidth)
                    return new(true, false, t, hit, Vector3.UnitZ);
            }
            if (to.Z < z && from.Z >= z)
            {
                float t = (from.Z - z) / (from.Z - to.Z);
                return new(true, false, t, Vector3.Lerp(from, to, t), Vector3.UnitZ);
            }
            return new(false, false, 1, to, Vector3.Zero);
        }
        public bool TryOrigin(Vector3 p, bool crouch, out Vector3 feet) { feet = p with { Z = 0 }; return p.Z < 18; }
        public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) => true;
    }

    static Flight Pop(Vector3 p) => new(true, "smoke", p, 2, 1, p, Vector3.Zero);
    static SolveRequest Query => new() { A = new(0, 0, 0), B = new(0, 0, 2), TargetMode = "smoke",
        Kinds = [NadeKind.Smoke], TargetRadius = 8, OriginRadius = 0 };

    [Test]
    public void HighConnectedSmokeKeepsXyPrecisionAndExactModeKeepsZ()
    {
        var metric = new TargetMetric(Query, new World());
        Assert.That(metric.Error(Pop(new(6, 0, 202))), Is.EqualTo(6));
        Assert.That(metric.Error(Pop(new(9, 0, 202))), Is.GreaterThan(8));
        Assert.That(metric.Error(Pop(new(0, 0, 303))), Is.GreaterThan(8));
        Assert.That(metric.Error(Pop(new(0, 0, -20))), Is.GreaterThan(8));
        Assert.That(new TargetMetric(Query with { TargetMode = "landing" }, new World()).Error(Pop(new(0, 0, 202))), Is.EqualTo(200));
        Assert.That(metric.Error(Pop(new(0, 0, 202)) with { Detonated = false }), Is.EqualTo(float.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => (Query with { Kinds = [NadeKind.Flash] }).Validate());
    }

    [Test]
    public void LedgeCanConnectAroundItsEdgeButSealedFloorCannot()
    {
        var high = Pop(new(0, 0, 202));
        Assert.That(new TargetMetric(Query, new World(40)).Error(high), Is.EqualTo(0));
        Assert.That(new TargetMetric(Query, new World(1000)).Error(high), Is.GreaterThan(8));
    }

    [Test]
    public void PolygonUsesItsLocalHeightAndHorizontalFootprint()
    {
        var query = Query with { TargetPolygon = [new(0, 0, 0), new(100, 0, 100), new(100, 100, 100), new(0, 100, 0)] };
        var area = new TargetArea(query.TargetPolygon);
        Assert.That(area.ClosestHorizontalPoint(new(20, 30, 220)), Is.EqualTo(new Vector3(20, 30, 20)));
        var metric = new TargetMetric(query, new World());
        Assert.That(metric.Error(Pop(new(20, 30, 220))), Is.EqualTo(0));
        Assert.That(metric.Error(Pop(new(-9, 30, 220))), Is.GreaterThan(8));
    }
}
