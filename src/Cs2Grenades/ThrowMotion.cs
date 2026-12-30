using System.Numerics;

namespace Cs2Grenades;

public readonly record struct MotionVector(float X, float Y, float Z)
{
    [System.Text.Json.Serialization.JsonIgnore] public Vector3 Vector => new(X, Y, Z);
    public static MotionVector From(Vector3 p) => new(p.X, p.Y, p.Z);
}

public sealed record MotionProfile(string Motion, int RunTicks, bool Crouch, MotionVector EyeOffset,
    MotionVector CenterOffset, MotionVector Velocity, MotionVector[] BodyPath, bool[] Grounded)
{
    public string MoveDirection { get; init; } = "forward";
    public MotionFrame[] Frames { get; init; } = [];
}
public sealed record MotionFrame(MotionVector Feet, MotionVector Velocity, uint Flags,
    float DuckAmount, float DuckSpeed, bool Ducked, bool Ducking, bool DesiresDuck);

public static class ThrowSequence
{
    public const int ReleaseTick = 128;
    public static bool Jumps(string motion) => motion is "jump" or "runJump";
    public static bool Runs(string motion) => motion is "run" or "runJump";
    public static ulong Buttons(int tick, float strength, bool crouch, string motion, int runTicks, string moveDirection = "forward")
    {
        ulong attack = strength switch { 1 => 1UL, .5f => 1UL | (1UL << 11), 0 => 1UL << 11, _ => throw new ArgumentException("Invalid strength") };
        return (crouch ? 4UL : 0) | (tick is >= 64 and < ReleaseTick ? attack : 0)
            | (Runs(motion) && tick >= ReleaseTick - runTicks && tick < ReleaseTick + 16 ? MovementButton(moveDirection) : 0)
            | (Jumps(motion) && tick == ReleaseTick ? 2UL : 0);
    }
    public static ulong MovementButton(string direction) => direction switch {
        "forward" => 8UL, "left" => 512UL, "right" => 1024UL, "back" => 16UL,
        _ => throw new ArgumentException("Unknown movement direction")
    };
    public static (float Forward, float Left) Axes(ulong buttons) =>
        (((buttons & 8) != 0 ? 450 : 0) - ((buttons & 16) != 0 ? 450 : 0),
         ((buttons & 512) != 0 ? 450 : 0) - ((buttons & 1024) != 0 ? 450 : 0));
    public static Vector3 Direction(string direction) => direction switch {
        "forward" => Vector3.UnitX, "left" => Vector3.UnitY, "right" => -Vector3.UnitY, "back" => -Vector3.UnitX,
        _ => throw new ArgumentException("Unknown movement direction")
    };
    public static (int RunTicks, string MoveDirection)[] Variants(IEnumerable<MotionProfile> profiles, string motion, bool crouch) =>
        motion == "still" ? [(0, "forward")] : profiles.Where(p => p.Motion == motion && p.Crouch == crouch)
            .Select(p => (p.RunTicks, p.MoveDirection)).Distinct().OrderBy(p => p.RunTicks).ThenBy(p => p.MoveDirection).ToArray();
    public static Vector3 Rotate(Vector3 p, float yaw)
    {
        float angle = yaw * MathF.PI / 180, c = MathF.Cos(angle), s = MathF.Sin(angle);
        return new(p.X * c - p.Y * s, p.X * s + p.Y * c, p.Z);
    }
}
