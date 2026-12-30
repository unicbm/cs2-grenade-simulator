using System.Numerics;
using System.Text.Json;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed partial class BotService
{
    sealed record PickQuery(float[] Eye, float[] Direction, string Point);

    static float[] XYZ(Vector3 point) => [point.X, point.Y, point.Z];

    byte[] Pick(Source2MapArena scene, PickQuery input)
    {
        if (input.Eye is not [var x, var y, var z] || input.Direction is not [var dx, var dy, var dz]
            || input.Point is not ("a" or "b"))
            throw new ArgumentException("Expected a camera ray and a point (a or b).");
        var eye = new Vector3(x,y,z);
        var direction = new Vector3(dx,dy,dz);
        if (!SolveRequest.Finite(eye) || eye.LengthSquared() > 65536f * 65536f
            || !float.IsFinite(direction.LengthSquared()) || direction.LengthSquared() < 1e-10f)
            throw new ArgumentException("Invalid camera ray.");

        // Trace against physical surfaces without invisible player/utility clip brushes.
        // A tiny box is more robust against thin triangles than a zero-extent SAT sweep.
        var hit = scene.TraceSmokeSpace(eye, eye + Vector3.Normalize(direction) * 32768, .03125f);
        if (hit.StartSolid) throw new ArgumentException("Move the camera out of the wall and try again.");
        if (!hit.Hit) throw new ArgumentException("No surface here. Aim at the map.");
        var point = hit.End;
        if (input.Point == "a")
        {
            // Snap only to the selected floor, never through a ceiling to a different level.
            if (hit.Normal.Z < .7f || !scene.TryGround(point, out var feet, above: 18, below: 18)
                || Math.Abs(feet.Z - point.Z) > 18 || scene.TracePawn(feet, feet, true).StartSolid)
                throw new ArgumentException("Choose a walkable surface with room to stand or crouch.");
            point = feet;
        }
        return JsonSerializer.SerializeToUtf8Bytes(new { position = XYZ(point) }, compact);
    }

    // Only replay returned candidates. The search itself does not need per-step telemetry.
    object Playback(NadeKind kind, Solution s)
    {
        var feet = s.Feet.ToVector3();
        var eye = feet + Vector3.UnitZ * world!.EyeHeight(feet, s.Crouch);
        var physics = new GrenadePhysics(world, settings);
        List<float[]> path = [], bouncesXYZ = [];
        List<float> times = [];
        int contactStep = -1;
        float remaining = 0;
        var flight = physics.SimulateFromRelease(kind, s.ReleasePosition.ToVector3(), s.ReleaseVelocity.ToVector3(), step =>
        {
            float time = step.Seconds;
            if (step.Contact is { } hit)
            {
                if (step.Step != contactStep) remaining = GrenadePhysics.Dt;
                contactStep = step.Step;
                remaining *= 1 - hit.Fraction;
                time -= remaining;
                bouncesXYZ.Add(XYZ(step.Position));
            }
            else if (step.Phase == "step" && step.Step % 4 != 0) return;
            if (times.Count > 0 && time <= times[^1])
            {
                path[^1] = XYZ(step.Position);
                return;
            }
            times.Add(time);
            path.Add(XYZ(step.Position));
        });
        if (!flight.Detonated || flight.Position != s.DetonationPosition.ToVector3()
            || flight.Seconds != s.Seconds || flight.Bounces != s.Bounces)
            throw new InvalidOperationException("Trajectory replay diverged from the selected throw.");
        return new {
            s.Pitch, s.Yaw, s.Error, s.Feet, s.Strength, s.Crouch, s.Seconds, s.Bounces,
            label = $"{(s.Crouch ? "Crouch" : "Stand")} · {s.Strength:P0} · {s.Seconds:F2}s",
            path, times, bouncesXYZ, eye = XYZ(eye)
        };
    }
}
