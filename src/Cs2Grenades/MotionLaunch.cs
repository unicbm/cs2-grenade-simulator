using System.Numerics;

namespace Cs2Grenades;

public sealed record MotionLaunch(Vector3 Center, Vector3 Eye, Vector3 Velocity, Vector3[] Path)
{
    public static MotionLaunch? Resolve(IThrowWorld world, ThrowInput input)
    {
        if (!world.CanMoveBody(input.Feet, input.Feet, false)) return null;
        if (input.Motion == "still") return new(input.Feet + Vector3.UnitZ * (input.Crouch ? 27 : 36),
            input.Feet + Vector3.UnitZ * world.EyeHeight(input.Feet, input.Crouch), Vector3.Zero, []);
        var profile = world.MotionProfiles.FirstOrDefault(p => p.Motion == input.Motion && p.RunTicks == input.RunTicks && p.MoveDirection == input.MoveDirection && p.Crouch == input.Crouch);
        if (profile is null) return null;
        Vector3 Place(MotionVector p) => input.Feet + ThrowSequence.Rotate(p.Vector, input.Yaw);
        for (int i = 0; i < profile.Frames.Length; i++)
        {
            var frame = profile.Frames[i];
            var from = i == 0 ? input.Feet : Place(profile.Frames[i - 1].Feet);
            if (i > 0 && frame.Feet == profile.Frames[i - 1].Feet && frame.Ducked == profile.Frames[i - 1].Ducked) continue;
            if (!world.CanMoveBody(from, Place(frame.Feet), frame.Ducked)) return null;
        }
        var path = profile.BodyPath.Select(Place).ToArray();
        var previous = input.Feet;
        for (int i = 0; i < path.Length; i++)
        {
            if (!world.CanMoveBody(previous, path[i], input.Crouch)) return null;
            if (profile.Grounded[i] && (!world.TryOrigin(path[i], input.Crouch, out var floor) || MathF.Abs(floor.Z - path[i].Z) > .5f)) return null;
            previous = path[i];
        }
        var eye = Place(profile.EyeOffset);
        if (!ThrowSequence.Jumps(input.Motion))
        {
            var feet = Place(profile.CenterOffset) - Vector3.UnitZ * (input.Crouch ? 27 : 36);
            eye.Z += world.EyeHeight(feet, input.Crouch) - (input.Crouch ? 45.96875f : 63.96875f);
        }
        return new(Place(profile.CenterOffset), eye, ThrowSequence.Rotate(profile.Velocity.Vector, input.Yaw), path);
    }
}
