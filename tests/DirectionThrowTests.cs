using System.Numerics;
using System.Text.Json;
using Cs2Grenades.Geometry;
using NUnit.Framework;

namespace Cs2Grenades.Tests;

public sealed class DirectionThrowTests
{
    sealed class World(IReadOnlyList<MotionProfile> profiles, bool blockLeft = false) : IThrowWorld
    {
        public IReadOnlyList<MotionProfile> MotionProfiles => profiles;
        public ProjectileTrace Sweep(Vector3 a, Vector3 b, float extent) => new(false, false, 1, b, Vector3.Zero);
        public bool TryOrigin(Vector3 p, bool crouch, out Vector3 feet) { feet = p with { Z = 0 }; return true; }
        public bool CanReachOrigin(Vector3 a, Vector3 b, bool crouch) => true;
        public bool CanMoveBody(Vector3 a, Vector3 b, bool crouch) => !blockLeft || b.Y <= 32;
    }
    static MotionProfile Profile(string direction)
    {
        var d = ThrowSequence.Direction(direction);
        return new("run", 24, false, MotionVector.From(d * 48 + Vector3.UnitZ * 64),
            MotionVector.From(d * 48 + Vector3.UnitZ * 36), MotionVector.From(d * 200),
            [new(0,0,0), MotionVector.From(d * 48)], [true, true]) { MoveDirection = direction };
    }

    [TestCase("forward", 8UL, 450f, 0f)]
    [TestCase("left", 512UL, 0f, 450f)]
    [TestCase("right", 1024UL, 0f, -450f)]
    [TestCase("back", 16UL, -450f, 0f)]
    public void ReplayAxesAndButtonsAgreeAtRelease(string direction, ulong bit, float forward, float left)
    {
        var buttons = ThrowSequence.Buttons(128, 1, true, "runJump", 24, direction);
        Assert.That(buttons, Is.EqualTo(bit | 2UL | 4UL));
        Assert.That(ThrowSequence.Axes(buttons), Is.EqualTo((forward,left)));
        Assert.That(ThrowSequence.Axes(ThrowSequence.Buttons(103, 1, false, "run", 24, direction)), Is.EqualTo((0f,0f)));
    }

    [Test]
    public void SidewaysSpeedDoesNotRotateAimOrReuseForwardLaunchCache()
    {
        var world = new World([Profile("forward"),Profile("left"),Profile("right"),Profile("back")]);
        var physics = new GrenadePhysics(world,new());
        var input = new ThrowInput(Vector3.Zero, 9, 0, 1, false) { Motion="run",RunTicks=24 };
        foreach(var direction in new[]{"forward","left","right","back"})
        {
            var flight = physics.Simulate(NadeKind.He,input with { MoveDirection=direction });
            var expected = new Vector3(675,0,0) + ThrowSequence.Direction(direction)*250;
            Assert.That(Vector3.Distance(flight.ReleaseVelocity,expected),Is.LessThan(.001),direction);
        }
        var rotated = physics.Launch(input with { MoveDirection="left",Yaw=90 })!;
        Assert.That(rotated.Velocity.X,Is.EqualTo(-200).Within(.001));
        Assert.That(rotated.Velocity.Y,Is.EqualTo(0).Within(.001));
    }

    [Test]
    public void HullRejectsLeftWallWithoutRejectingRightOrBack()
    {
        var physics = new GrenadePhysics(new World([Profile("left"),Profile("right"),Profile("back")],true),new());
        var input = new ThrowInput(Vector3.Zero,9,0,1,false) { Motion="run",RunTicks=24 };
        Assert.That(physics.Launch(input with { MoveDirection="left" }),Is.Null);
        Assert.That(physics.Launch(input with { MoveDirection="right" }),Is.Not.Null);
        Assert.That(physics.Launch(input with { MoveDirection="back" }),Is.Not.Null);
    }
}
