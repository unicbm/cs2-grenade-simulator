using System.Numerics;

namespace Cs2Grenades;

internal sealed class TimedThrowSeeds
{
    const float Fuse = GrenadePhysics.TimedFuseSeconds, Offset = 16;
    readonly record struct Launch(Vector3 Feet, bool Crouch, float Strength, Vector3 Q, float Speed);
    readonly record struct Plane(Vector3 N, float D);
    readonly record struct Candidate(ThrowInput Input, float Miss);
    readonly List<Launch> launches = [];
    readonly GrenadePhysics physics;
    readonly Vector3 target, gravity;

    internal TimedThrowSeeds(IThrowWorld world, GrenadePhysics physics,
        List<(Vector3 Feet, bool Crouch)> origins, float[] strengths, Vector3 target)
    {
        this.physics = physics;
        this.target = target;
        gravity = -Vector3.UnitZ * (physics.Settings.Gravity * physics.Settings.GravityScale);
        foreach (var (feet, crouch) in origins)
        {
            float eye = world.EyeHeight(feet, crouch);
            foreach (float strength in strengths)
                launches.Add(new(feet, crouch, strength, feet + Vector3.UnitZ * (eye + 12 * strength - 12), physics.Speed(strength)));
        }
    }

    static ThrowInput Input(Launch s, Vector3 f)
    {
        float yaw = MathF.Atan2(f.Y, f.X) * 180 / MathF.PI;
        float pitch = GrenadePhysics.ViewPitch(-MathF.Atan2(f.Z, new Vector2(f.X, f.Y).Length()) * 180 / MathF.PI);
        return new(s.Feet, Math.Clamp(pitch, -89, 89), yaw, s.Strength, s.Crouch);
    }

    internal IEnumerable<ThrowInput> Direct(float radius)
    {
        List<Candidate> seeds = [];
        foreach (var s in launches)
        {
            var d = target - s.Q - gravity * (.5f * Fuse * Fuse);
            float length = Offset + s.Speed * Fuse;
            if (MathF.Abs(d.Length() - length) > radius) continue;
            var input = Input(s, d);
            float error = Vector3.Distance(d, length * GrenadePhysics.Forward(input.Pitch, input.Yaw));
            if (error <= radius) seeds.Add(new(input, error));
        }
        return seeds.OrderBy(c => c.Miss).Select(c => c.Input);
    }

    List<Plane> ProbePlanes()
    {
        List<Plane> planes = [];
        void Probe(Vector3 a, Vector3 b)
        {
            var hit = physics.Probe(a, b);
            if (!hit.Hit || hit.StartSolid) return;
            var n = hit.Normal;
            // The swept box center at contact already includes its support distance.
            float d = Vector3.Dot(n, hit.End);
            if (!planes.Any(p => Vector3.Dot(p.N, n) > .999f && MathF.Abs(p.D - Vector3.Dot(p.N, hit.End)) < 3))
                planes.Add(new(n, d));
        }
        foreach (var center in new[] { launches[0].Q, target })
        {
            for (int i = 0; i < 12; i++)
            {
                float angle = i * MathF.Tau / 12;
                Probe(center, center + 768 * new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0));
            }
            Probe(center + 8 * Vector3.UnitZ, center - 192 * Vector3.UnitZ);
        }
        return planes;
    }

    internal IEnumerable<ThrowInput> OneContact(float radius, CancellationToken cancel)
    {
        if (launches.Count == 0) yield break;
        List<Candidate> seeds = [];
        foreach (var plane in ProbePlanes())
            foreach (var launch in launches)
            {
                if (cancel.IsCancellationRequested) yield break;
                if (BestOnPlane(launch, plane, radius) is { } candidate) seeds.Add(candidate);
            }
        foreach (var c in seeds.OrderBy(c => c.Miss)) yield return c.Input;
    }

    // At a given contact time the plane equation fixes f.n. All possible endpoints
    // then form a circle in the tangent plane. Point its radius toward the target.
    Candidate? BestOnPlane(Launch s, Plane plane, float radius)
    {
        var n = plane.N;
        var displacement = target - s.Q;
        float startDistance = Vector3.Dot(s.Q, n) - plane.D;
        float targetDistance = Vector3.Dot(target, n) - plane.D;
        if (startDistance <= 0 || targetDistance < -radius) return null;
        float elasticity = physics.Settings.Elasticity;
        float normalGravity = Vector3.Dot(gravity, n);
        var targetTangent = displacement - n * Vector3.Dot(displacement, n);
        var tangentGravity = gravity - n * normalGravity;
        float best = radius * radius, bestTime = 0;
        Vector3 direction = default;
        void TryTime(float t)
        {
            if (t <= 0 || t >= Fuse) return;
            float remaining = Fuse - t;
            float normalDirection = -(startDistance + .5f * normalGravity * t*t) / (Offset + s.Speed*t);
            float impactSpeedNormal = s.Speed*normalDirection + normalGravity*t;
            if (MathF.Abs(normalDirection) > 1 || impactSpeedNormal >= 0 || startDistance + Offset*normalDirection < 0) return;
            float normalError = elasticity * (-impactSpeedNormal + .03125f)*remaining + .5f*normalGravity*remaining*remaining - targetDistance;
            if (normalError*normalError > best) return;
            float k = Offset + s.Speed*(t + elasticity * remaining);
            var w = targetTangent - tangentGravity*(.5f*t*t + elasticity * t * remaining + .5f*remaining*remaining);
            float length = w.Length(), tangent = MathF.Sqrt(MathF.Max(0, 1-normalDirection*normalDirection));
            if (length < .0001f) return;
            float tangentError = length - k*tangent;
            float missSquared = normalError*normalError + tangentError*tangentError;
            if (missSquared >= best) return;
            best = missSquared;
            bestTime = t;
            direction = n*normalDirection + w*(tangent/length);
        }
        // Sample every four physics substeps and refine the best admissible interval.
        const float step = Fuse / 52;
        for (int i = 1; i < 52; i++) TryTime(i*step);
        if (bestTime == 0) return null;
        float center = bestTime;
        for (int i = -3; i <= 3; i++) TryTime(center + i*(step/4));
        return new(Input(s, direction), MathF.Sqrt(best));
    }
}
