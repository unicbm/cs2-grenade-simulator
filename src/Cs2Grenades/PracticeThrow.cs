using System.Numerics;

namespace Cs2Grenades;

internal static class PracticeThrow
{
    // Eye height can be adjusted by terrain or interpolated during a duck.
    // Pass the actual hull stance whenever the movement kernel has it.
    internal static object Launch(IThrowWorld world, PhysicsSettings settings, NadeKind kind,
        Vector3 feet, Vector3 velocity, float eyeHeight, float pitch, float yaw, float strength,
        bool? crouch = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentException("Unknown grenade kind.");
        bool ducked = crouch ?? eyeHeight < 55;
        var center = feet + Vector3.UnitZ * (ducked ? 27 : 36);
        var eye = feet + Vector3.UnitZ * eyeHeight;
        var launch = new MotionLaunch(center, eye, velocity, []);
        var trace = new ThrowTrace();
        var flight = new GrenadePhysics(world, settings).SimulateLaunch(
            kind, launch, pitch, yaw, strength, observe: trace.Record);

        return new
        {
            kind = kind.ToString().ToLowerInvariant(), pitch, yaw, strength, crouch = ducked,
            feet = XYZ(feet), eye = XYZ(eye), velocity = XYZ(velocity),
            releasePosition = XYZ(flight.ReleasePosition), releaseVelocity = XYZ(flight.ReleaseVelocity),
            endpoint = XYZ(flight.Position), seconds = flight.Seconds, bounces = flight.Bounces,
            detonated = flight.Detonated, endReason = flight.EndReason,
            path = trace.Path, times = trace.Times, bouncesXYZ = trace.BouncesXYZ
        };
    }

    static float[] XYZ(Vector3 p) => [p.X, p.Y, p.Z];

    internal sealed class ThrowTrace
    {
        internal List<float[]> Path { get; } = [];
        internal List<float[]> BouncesXYZ { get; } = [];
        internal List<float> Times { get; } = [];
        int contactStep = -1;
        float remaining;

        internal void Record(FlightStep step)
        {
            float time = step.Seconds;
            if (step.Contact is { } hit)
            {
                // Multiple bounces can consume consecutive fractions of one substep.
                if (step.Step != contactStep) remaining = GrenadePhysics.Dt;
                contactStep = step.Step;
                remaining *= 1 - hit.Fraction;
                time -= remaining;
                BouncesXYZ.Add(XYZ(step.Position));
            }
            else if (step.Phase == "step" && step.Step % 4 != 0) return;
            if (Times.Count > 0 && time <= Times[^1])
            {
                Path[^1] = XYZ(step.Position);
                return;
            }
            Times.Add(time);
            Path.Add(XYZ(step.Position));
        }
    }
}
