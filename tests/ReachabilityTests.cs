using System.Numerics;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public class ReachabilityTests
{
    internal sealed class Floor : IThrowWorld
    {
        public bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet)
        {
            feet = near with { Z = 0 };
            return crouch;
        }

        public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) => crouch;

        public ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent)
        {
            if (to.Z >= halfExtent || from.Z <= to.Z) return new(false, false, 1, to, Vector3.Zero);
            float fraction = Math.Clamp((from.Z - halfExtent) / (from.Z - to.Z), 0, 1);
            return new(true, false, fraction, Vector3.Lerp(from, to, fraction), Vector3.UnitZ);
        }
    }

    [TestCase("smoke")]
    [TestCase("he")]
    [TestCase("flash")]
    [TestCase("molotov")]
    public void FixedOriginSamplesReplayAndRespectStance(string kind)
    {
        var world = new Floor();
        var query = new BotSolveRequest("de_dust2", kind, default, default, 256, 0).Query();
        var result = Reachability.Sample(world, new(), query);
        Assert.That(result.Solutions.Length, Is.InRange(10, 192));
        Assert.That(result.Solutions, Is.EqualTo(Reachability.Sample(world, new(), query).Solutions));
        var physics = new GrenadePhysics(world, new());
        foreach (var s in result.Solutions)
        {
            Assert.That(s.Crouch, Is.True);
            Assert.That(s.Feet, Is.EqualTo(query.A));
            var flight = physics.Simulate(query.Kinds[0], new(s.Feet.ToVector3(), s.Pitch, s.Yaw, s.Strength, s.Crouch));
            Assert.That(flight.Detonated, Is.True);
            Assert.That(flight.Position, Is.EqualTo(s.DetonationPosition.ToVector3()));
            if (kind == "molotov") Assert.That(flight.EndReason, Is.EqualTo("slope_contact_proxy"));
        }
    }

    [Test]
    public void DoesNotMoveToAnotherLevel()
    {
        var query = new BotSolveRequest("de_dust2", "smoke", new(0,0,180), default, 256, 0).Query();
        var result = Reachability.Sample(new Floor(), new(), query);
        Assert.That(result.Status, Is.EqualTo("no_valid_origin"));
        Assert.That(result.Evaluations, Is.Zero);
    }
}
