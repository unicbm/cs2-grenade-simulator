using System.Numerics;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public class ReverseSearchTests
{
    [Test]
    public void FixedTargetReturnsDistinctReplayableOriginsWithinOneBudget()
    {
        var world = new ReachabilityTests.Floor();
        var physics = new GrenadePhysics(world, new());
        var witness = physics.Simulate(NadeKind.He, new(Vector3.Zero, -10, 0, 1, true));
        var target = Float3.From(witness.Position);
        var query = new BotSolveRequest("de_dust2", "he", target, target, 1024, 0).Query()
            with { MaxSolutionsPerKind = 3, EndpointOnly = false };
        Vector3[] origins = [Vector3.Zero, Vector3.UnitX, new(2 * target.X, 0, 0), new(target.X, target.X, 0)];
        var result = ReverseSearch.Solve(origins, world, new(), query);
        Assert.That(result.Evaluations, Is.InRange(1, query.MaxEvaluationsPerKind));
        Assert.That(result.Solutions.Length, Is.InRange(2, 3));
        foreach (var s in result.Solutions)
        {
            Assert.That(s.Crouch, Is.True);
            Assert.That(origins, Does.Contain(s.Feet.ToVector3()));
            Assert.That(result.Solutions.Count(other =>
                Vector3.Distance(s.Feet.ToVector3(), other.Feet.ToVector3()) < 96), Is.EqualTo(1));
            var replay = physics.Simulate(NadeKind.He, new(s.Feet.ToVector3(), s.Pitch, s.Yaw, s.Strength, s.Crouch));
            Assert.That(replay.Detonated, Is.True);
            Assert.That(Vector3.Distance(replay.Position, target.ToVector3()), Is.LessThanOrEqualTo(query.TargetRadius));
        }
    }

    [Test]
    public void InvalidLayersAndPointBlankOriginsAreSkipped()
    {
        var query = new BotSolveRequest("de_dust2", "smoke", default, default, 128).Query();
        var result = ReverseSearch.Solve([Vector3.Zero, new(500, 0, 300)], new ReachabilityTests.Floor(), new(), query);
        Assert.That(result.Status, Is.EqualTo("no_valid_origin"));
        Assert.That(result.Evaluations, Is.Zero);
    }
}
