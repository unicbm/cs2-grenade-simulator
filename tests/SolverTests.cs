using System.Numerics;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public sealed class SolverTests
{
    private sealed class FloorWorld(bool block = false) : IThrowWorld
    {
        public ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent)
        {
            if (block) return new(true, true, 0, from, Vector3.UnitX);
            if (from.Z < halfExtent - .001f) return new(true, true, 0, from, Vector3.UnitZ);
            if (to.Z < halfExtent && to.Z < from.Z)
            {
                float fraction = (from.Z - halfExtent) / (from.Z - to.Z);
                return new(true, false, fraction, Vector3.Lerp(from, to, fraction), Vector3.UnitZ);
            }
            return new(false, false, 1, to, Vector3.Zero);
        }
        public bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet) { feet = near with { Z = 0 }; return !block; }
        public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) => !block;
    }

    [TestCase(245,0,0)]
    [TestCase(0,-210,0)]
    [TestCase(120,60,219)]
    public void PracticeInheritsMotionAndRecordsTimedBounces(float x, float y, float z)
    {
        System.Text.Json.JsonElement Sim(Vector3 v) => System.Text.Json.JsonSerializer.SerializeToElement(
            PracticeThrow.Launch(new FloorWorld(), new(), NadeKind.He, new(0,0,24), v, 64, -10, 0, 1));
        var v = new Vector3(x,y,z);
        var still = Sim(Vector3.Zero);
        var shot = Sim(v);
        for (int i = 0; i < 3; i++)
        {
            var delta = shot.GetProperty("releaseVelocity")[i].GetSingle() - still.GetProperty("releaseVelocity")[i].GetSingle();
            Assert.That(delta, Is.EqualTo(v[i]*1.25f).Within(.001f));
        }
        var times = shot.GetProperty("times").EnumerateArray().Select(t=>t.GetSingle()).ToArray();
        Assert.That(times, Is.Ordered.Ascending);
        Assert.That(shot.GetProperty("path").GetArrayLength(), Is.EqualTo(times.Length));
        Assert.That(times[^1], Is.EqualTo(shot.GetProperty("seconds").GetSingle()).Within(.001f));
        Assert.That(shot.GetProperty("bouncesXYZ").GetArrayLength(), Is.EqualTo(shot.GetProperty("bounces").GetInt32()));
    }

    [TestCase("he", NadeKind.He)]
    [TestCase("flash", NadeKind.Flash)]
    [TestCase("smoke", NadeKind.Smoke)]
    [TestCase("molotov", NadeKind.Molotov)]
    public void BotFirstSolutionMatchesDetailedReplayWithoutRetracing(string name, NadeKind kind)
    {
        var world = new FloorWorld();
        var witness = new GrenadePhysics(world, new()).Simulate(kind, new(Vector3.Zero, -10, 0, 1, false));
        var query = new BotSolveRequest("de_dust2", name, new(), Float3.From(witness.Position), 96).Query();
        var detailed = new InverseSolver(world, new());
        var online = new InverseSolver(world, new());
        var expected = detailed.Solve(query with { EndpointOnly = false })[0];
        var actual = online.Solve(query)[0];
        var full = expected.Solutions.Single();
        var first = actual.Solutions.Single();

        Assert.That(full.Path, Is.Not.Empty);
        if (kind == NadeKind.Molotov) Assert.That(full.FireArea, Is.Not.Empty);
        Assert.That(first.Path, Is.Empty);
        Assert.That(first.ApproachPath, Is.Empty);
        Assert.That(first.FireArea, Is.Empty);
        Assert.That((first.Feet, first.ReleasePosition, first.ReleaseVelocity, first.DetonationPosition, first.FlightTicks, first.Error),
            Is.EqualTo((full.Feet, full.ReleasePosition, full.ReleaseVelocity, full.DetonationPosition, full.FlightTicks, full.Error)));
        Assert.That(actual.Status, Is.EqualTo(expected.Status));
        Assert.That(actual.Evaluations, Is.EqualTo(expected.Evaluations));
        Assert.That(online.Simulations, Is.EqualTo(actual.Evaluations));
        Assert.That(detailed.Simulations, Is.EqualTo(online.Simulations + 1));
    }

    [TestCase(2, true)]
    [TestCase(4096, false)]
    public void SmokeReusesMissesWhenAddingFeetWithoutChangingTheSearch(float targetZ, bool found)
    {
        var world = new FloorWorld();
        var query = new BotSolveRequest("de_dust2", "smoke", new(), new(662, 79, targetZ), 384, 48, 1).Query();
        var reference = new InverseSolver(world, new());
        var expected = reference.Solve(query with { EndpointOnly = false }).Single();
        var online = new InverseSolver(world, new());
        var actual = online.Solve(query).Single();

        Assert.That(actual.Status, Is.EqualTo(expected.Status));
        Assert.That(actual.NearestMiss, Is.EqualTo(expected.NearestMiss));
        Assert.That(actual.NearestAttempt, Is.EqualTo(expected.NearestAttempt));
        Assert.That(actual.Solutions.Length, Is.EqualTo(found ? 1 : 0));
        Assert.That(actual.Evaluations, Is.LessThan(expected.Evaluations));
        Assert.That(online.Simulations, Is.EqualTo(actual.Evaluations));
        if (found)
        {
            var a = actual.Solutions.Single();
            var b = expected.Solutions.Single();
            Assert.That(a.OriginShift, Is.GreaterThan(0));
            Assert.That((a.Feet, a.Pitch, a.Yaw, a.ReleasePosition, a.ReleaseVelocity, a.DetonationPosition, a.FlightTicks, a.Error),
                Is.EqualTo((b.Feet, b.Pitch, b.Yaw, b.ReleasePosition, b.ReleaseVelocity, b.DetonationPosition, b.FlightTicks, b.Error)));
        }
    }

    private sealed class RampWorld : IThrowWorld
    {
        static readonly Vector3 Normal = Vector3.Normalize(Vector3.UnitX + Vector3.UnitZ);
        public ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent)
        {
            float plane = -240 + halfExtent * (Normal.X + Normal.Z);
            float a = Vector3.Dot(from, Normal) - plane, b = Vector3.Dot(to, Normal) - plane;
            if (a < -.001f) return new(true, true, 0, from, Normal);
            if (b >= 0 || b >= a) return new(false, false, 1, to, Vector3.Zero);
            float fraction = Math.Clamp(a / (a - b), 0, 1);
            return new(true, false, fraction, Vector3.Lerp(from, to, fraction), Normal);
        }
        public bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet) { feet = near; return true; }
        public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) => true;
    }

    [Test]
    public void TimedReachIncludesShiftedFeetAndTargetTolerance()
    {
        var world = new RampWorld();
        var physics = new GrenadePhysics(world, new());
        var witness = physics.Simulate(NadeKind.He, new(new(32, 0, 0), GrenadePhysics.ViewPitch(0), 0, 1, false));
        var b = witness.Position + 15.5f * Vector3.UnitX;
        var near = new BotSolveRequest("de_dust2", "he", new(), Float3.From(b), 384, OriginRadius: 32, TargetRadius: 16);
        Assert.That(new InverseSolver(world, new()).Solve(near.Query()).Single().Solutions, Has.Length.EqualTo(1));

        var far = near with { B = Float3.From(b + 12 * Vector3.UnitX) };
        var solver = new InverseSolver(world, new());
        Assert.That(solver.Solve(far.Query()).Single().Status, Is.EqualTo("no_candidate_within_budget"));
        Assert.That(solver.Simulations, Is.Zero);
        Assert.That(new InverseSolver(new FloorWorld(block: true), new()).Solve(far.Query()).Single().Status,
            Is.EqualTo("no_valid_origin"));
        Assert.Throws<ArgumentException>(() => solver.Solve(far.Query(), proposals: [new(Vector3.UnitX * 4096, 0, 0, 1, false)]));
    }

    [Test]
    public void TimedReachAllowsGravityRedirectedByASlope()
    {
        var world = new RampWorld();
        var settings = new PhysicsSettings { Gravity = 3000, GravityScale = 1, Elasticity = .9f };
        var physics = new GrenadePhysics(world, settings);
        var flight = physics.Simulate(NadeKind.Flash, new(Vector3.Zero, GrenadePhysics.ViewPitch(0), 0, 1, false));
        Assert.That(flight.Detonated, Is.True);
        Assert.That(flight.Bounces, Is.GreaterThan(0));
        Assert.That(flight.Position.X, Is.GreaterThan(16 + physics.Speed(1) * GrenadePhysics.TimedFuseSeconds));
        Assert.That(flight.Position.X, Is.LessThanOrEqualTo(physics.MaxTimedHorizontalRange(1)));
        var query = new BotSolveRequest("de_dust2", "flash", new(), Float3.From(flight.Position), 32).Query();
        Assert.That(new InverseSolver(world, settings).Solve(query).Single().Evaluations, Is.Positive);
    }

    private sealed class LaunchCountingWorld(IThrowWorld world, IReadOnlyList<MotionProfile>? profiles = null) : IThrowWorld
    {
        public int BodyQueries { get; private set; }
        public int EyeQueries { get; private set; }
        public IReadOnlyList<MotionProfile> MotionProfiles => profiles ?? world.MotionProfiles;
        public ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent) => world.Sweep(from, to, halfExtent);
        public bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet) => world.TryOrigin(near, crouch, out feet);
        public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) => world.CanReachOrigin(from, to, crouch);
        public bool CanMoveBody(Vector3 from, Vector3 to, bool crouch)
        { BodyQueries++; return world.CanMoveBody(from, to, crouch); }
        public float EyeHeight(Vector3 feet, bool crouch)
        { EyeQueries++; return world.EyeHeight(feet, crouch); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StillLaunchReusesGeometryAcrossAimWithoutChangingFlight(bool blocked)
    {
        var world = new LaunchCountingWorld(new FloorWorld(blocked));
        var physics = new GrenadePhysics(world, new());
        foreach (var kind in Enum.GetValues<NadeKind>())
            for (int yaw = -180; yaw <= 180; yaw += 10)
            {
                var input = new ThrowInput(Vector3.Zero, -25, yaw, .5f, false);
                var expected = new GrenadePhysics(new FloorWorld(blocked), new()).Simulate(kind, input);
                Assert.That(physics.Simulate(kind, input), Is.EqualTo(expected), $"{kind}, yaw {yaw}");
            }
        Assert.That(world.BodyQueries, Is.EqualTo(1));
        Assert.That(world.EyeQueries, Is.EqualTo(blocked ? 0 : 1));
        physics.Launch(new(Vector3.Zero, -25, 0, .5f, true));
        physics.Launch(new(new(32, 0, 0), -25, 0, .5f, false));
        Assert.That(world.BodyQueries, Is.EqualTo(3), "Position and stance must keep separate launch entries");
    }

    [Test]
    public void MovingLaunchKeepsYawInItsGeometryCache()
    {
        var profile = new MotionProfile("run", 24, false, new(48, 0, 64), new(48, 0, 36), new(200, 0, 0),
            [new(0, 0, 0), new(48, 0, 0)], [true, true]);
        var world = new LaunchCountingWorld(new FloorWorld(), [profile]);
        var physics = new GrenadePhysics(world, new());
        var input = new ThrowInput(Vector3.Zero, -25, 0, 1, false) { Motion = "run", RunTicks = 24 };
        var forward = physics.Launch(input)!;
        int firstQueries = world.BodyQueries;
        var rotated = physics.Launch(input with { Yaw = 90 })!;
        Assert.That(world.BodyQueries, Is.GreaterThan(firstQueries));
        Assert.That(forward.Velocity, Is.EqualTo(new Vector3(200, 0, 0)));
        Assert.That(Vector3.Distance(rotated.Velocity, new(0, 200, 0)), Is.LessThan(.001));
        int bothQueries = world.BodyQueries;
        Assert.That(physics.Launch(input), Is.SameAs(forward));
        Assert.That(physics.Launch(input with { Yaw = 90 }), Is.SameAs(rotated));
        Assert.That(world.BodyQueries, Is.EqualTo(bothQueries));
    }

    [Test]
    public void ClipRetainsNativeBiasEvenForOutgoingVelocity()
    {
        Assert.That(GrenadePhysics.Clip(new(3, 4, -10), Vector3.UnitZ), Is.EqualTo(new Vector3(3, 4, 10.03125f)));
        Assert.That(GrenadePhysics.Clip(new(3, 4, 10), Vector3.UnitZ), Is.EqualTo(new Vector3(3, 4, 10.03125f)));
    }

    [Test]
    public void GravityUsesTrapezoidDisplacement()
    {
        var v = new Vector3(100, 20, 80);
        var d = GrenadePhysics.GravityStep(ref v, 320, 1f / 128);
        Assert.That(v.Z, Is.EqualTo(77.5f));
        Assert.That(d, Is.EqualTo(new Vector3(.78125f, .15625f, .615234375f)));
    }

    [TestCase(-89f)] [TestCase(-10f)] [TestCase(0f)] [TestCase(89f)]
    public void PitchSeedInverseMatchesThrowCorrection(float pitch) =>
        Assert.That(GrenadePhysics.ViewPitch(GrenadePhysics.CorrectPitch(pitch)), Is.EqualTo(pitch).Within(.0001));

    [Test]
    public void FullyCrouchedReleaseUses46UnitBaseEyeHeightBeforeTerrainCorrection()
    {
        var flight = new GrenadePhysics(new FloorWorld(), new()).Simulate(NadeKind.He,
            new(Vector3.Zero, 9, 0, .5f, true));
        Assert.That(flight.ReleasePosition, Is.EqualTo(new Vector3(16, 0, 40)));
        Assert.That(flight.ReleaseVelocity.Length(), Is.EqualTo(438.75f).Within(.001f));
    }

    [Test]
    public void ReleaseUsesCenterToForward16AndDoesNotApplySource1Backoff()
    {
        var physics = new GrenadePhysics(new FloorWorld(), new());
        var flight = physics.Simulate(NadeKind.He, new(Vector3.Zero, 9, 0, 1, false));
        Assert.That(flight.ReleasePosition.X, Is.EqualTo(16).Within(.001));
        Assert.That(flight.ReleasePosition.Z, Is.EqualTo(64).Within(.001));
        Assert.That(flight.ReleaseVelocity.Length(), Is.EqualTo(675).Within(.001));
        Assert.That(flight.Seconds, Is.EqualTo(1.625f));
        Assert.That(flight.FlightTicks, Is.EqualTo(104));
        Assert.That(physics.Simulations, Is.EqualTo(1));
    }

    [Test]
    public void ContactDetonationPreservesHalfOfAGameTick()
    {
        var physics = new GrenadePhysics(new FloorWorld(), new());
        var flight = physics.SimulateFromRelease(NadeKind.Molotov, new(0, 0, 2.001f), new(0, 0, -100));
        Assert.That(flight.Detonated, Is.True);
        Assert.That(flight.FlightTicks, Is.EqualTo(.5f));
        Assert.That(physics.Simulations, Is.EqualTo(1));
    }

    [TestCase(NadeKind.He)] [TestCase(NadeKind.Flash)] [TestCase(NadeKind.Molotov)] [TestCase(NadeKind.Smoke)]
    public void FlatWorldInverseRecoversIndependentTargetWithinHardBudget(NadeKind kind)
    {
        var request = new SolveRequest { A = new(0, 0, 0), B = new(450, 0, 5), OriginRadius = 32,
            TargetRadius = 48, Kinds = [kind], MaxSolutionsPerKind = 1, MaxEvaluationsPerKind = 256 };
        var result = new InverseSolver(new FloorWorld(), new()).Solve(request)[0];
        Assert.That(result.Solutions, Is.Not.Empty, $"{kind}: nearest={result.NearestMiss}");
        Assert.That(result.Evaluations, Is.LessThanOrEqualTo(256));
        foreach (var solution in result.Solutions)
        {
            Assert.That(Vector3.Distance(solution.Feet.ToVector3(), request.A.ToVector3()), Is.LessThanOrEqualTo(32.05f));
            Assert.That(Vector3.Distance(solution.DetonationPosition.ToVector3(), request.B.ToVector3()), Is.LessThanOrEqualTo(48));
        }
    }

    [Test]
    public void BlockedOriginDoesNotReturnAThrow()
    {
        var results = new InverseSolver(new FloorWorld(true), new()).Solve(new() { B = new(400, 0, 0) });
        Assert.That(results.All(r => r.Status == "no_valid_origin" && r.Evaluations == 0 && r.Solutions.Length == 0));
    }

    [Test]
    public void FarTargetFailsWithinBudgetWithoutClaimingUnreachable()
    {
        var results = new InverseSolver(new FloorWorld(), new()).Solve(new()
        { B = new(99999, 99999, 99999), MaxEvaluationsPerKind = 7 });
        Assert.That(results.All(r => r.Status == "no_candidate_within_budget" && r.Evaluations <= 7 && r.Solutions.Length == 0));
    }

    [Test]
    public void SmokeUsesRestAndMolotovContactInsteadOfSharedFuse()
    {
        var physics = new GrenadePhysics(new FloorWorld(), new());
        var input = new ThrowInput(Vector3.Zero, -5, 0, 1, false);
        var smoke = physics.Simulate(NadeKind.Smoke, input);
        var fire = physics.Simulate(NadeKind.Molotov, input);
        Assert.That(smoke.Detonated && smoke.Seconds >= 1.188f && smoke.EndReason == "smoke_rest_proxy");
        Assert.That(fire.Detonated && fire.EndReason == "slope_contact_proxy");
        Assert.That(smoke.Seconds, Is.GreaterThan(fire.Seconds));
    }

    [Test]
    public void QueryRejectsNonfiniteAndInvalidBudget()
    {
        Assert.Throws<ArgumentException>(() => new SolveRequest { A = new(float.NaN, 0, 0) }.Validate());
        Assert.Throws<ArgumentException>(() => new SolveRequest { MaxEvaluationsPerKind = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new SolveRequest { Kinds = [NadeKind.He, NadeKind.He] }.Validate());
    }

    [Test]
    public void RepeatedQueriesAreDeterministic()
    {
        var solver = new InverseSolver(new FloorWorld(), new());
        var query = new SolveRequest { B = new(450, 0, 5), MaxSolutionsPerKind = 1 };
        var a = solver.Solve(query); var b = solver.Solve(query);
        Assert.That(b.Select(r => (r.Evaluations, r.Sweeps, r.NearestMiss)), Is.EqualTo(a.Select(r => (r.Evaluations, r.Sweeps, r.NearestMiss))));
    }
}
