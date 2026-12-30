using System.Numerics;

namespace Cs2Grenades;

public readonly record struct FlightStep(int Step, float Seconds, string Phase, Vector3 Position,
    Vector3 Velocity, int Bounces, Cs2Grenades.Geometry.ProjectileTrace? Contact = null,
    Vector3 SweepStart = default, Vector3 SweepEnd = default);

// Native-derived arithmetic + explicitly approximate static-world collision/lifecycle.
// See README for the conformance boundary.
public sealed class GrenadePhysics(IThrowWorld world, PhysicsSettings settings)
{
    public const float TickInterval = 1f / 64;
    public const float Dt = TickInterval / 2;
    // The first 13-game-tick Think strictly after 1.5 s occurs at game tick 104.
    internal const int TimedFuseSteps = 208;
    internal const float TimedFuseSeconds = TimedFuseSteps * Dt;
    const float ClipBias = .03125f;
    public long Sweeps { get; private set; }
    public long Simulations { get; private set; }
    public PhysicsSettings Settings => settings;
    readonly Dictionary<(Vector3, float, bool, string, int, string), MotionLaunch?> launches = [];

    public MotionLaunch? Launch(ThrowInput input)
    {
        // Still launches only depend on position and stance; aiming does not move the body.
        var key = (input.Feet, input.Motion == "still" ? 0 : input.Yaw, input.Crouch, input.Motion, input.RunTicks, input.MoveDirection);
        if (!launches.TryGetValue(key, out var launch))
        {
            if (launches.Count >= 4096) launches.Clear();
            launches[key] = launch = MotionLaunch.Resolve(world, input);
        }
        return launch;
    }

    private Cs2Grenades.Geometry.ProjectileTrace Trace(Vector3 from, Vector3 to, float radius = 2)
    {
        Sweeps++;
        return world.Sweep(from, to, radius);
    }

    public Cs2Grenades.Geometry.ProjectileTrace Probe(Vector3 from, Vector3 to) => Trace(from, to);

    public static float CorrectPitch(float pitch) => pitch - (90 - MathF.Abs(pitch)) * (10f / 90);
    public static float ViewPitch(float corrected) => corrected < -10 ? (corrected + 10) * (9f / 8) : (corrected + 10) * .9f;
    public static Vector3 Forward(float pitch, float yaw)
    {
        float p = CorrectPitch(pitch) * (MathF.PI / 180), y = yaw * (MathF.PI / 180);
        return new(MathF.Cos(y) * MathF.Cos(p), MathF.Sin(y) * MathF.Cos(p), -MathF.Sin(p));
    }

    public float Speed(float strength) => Math.Clamp(settings.WeaponThrowVelocity * .9f, 15, 750) * (.3f + .7f * strength);

    internal double MaxTimedHorizontalRange(float strength)
    {
        // A stationary release starts at most 16 units from the feet in XY. Between
        // impacts gravity changes only Z. Even a slope that points the entire speed
        // into XY obeys |v'| <= elasticity * (|v| + ClipBias) for a unit normal.
        double speed = Speed(strength), elasticity = settings.Elasticity;
        double initialBound = Math.Max(speed, elasticity * ClipBias / (1 - elasticity));
        double maxImpactSpeed = initialBound + settings.Gravity * settings.GravityScale * (double)TimedFuseSeconds;
        return 16 + TimedFuseSeconds * Math.Max(speed, elasticity * (maxImpactSpeed + ClipBias));
    }

    public static Vector3 GravityStep(ref Vector3 velocity, float gravity, float dt)
    {
        float nextZ = velocity.Z - gravity * dt;
        var displacement = new Vector3(velocity.X * dt, velocity.Y * dt, (velocity.Z + nextZ) * .5f * dt);
        velocity.Z = nextZ;
        return displacement;
    }

    public static Vector3 Clip(Vector3 v, Vector3 n)
    {
        float dot = v.Z * n.Z + v.Y * n.Y;
        dot += v.X * n.X;
        float correction = MathF.Max(-dot * 2, 0) + ClipBias;
        return new(v.X + correction * n.X, v.Y + correction * n.Y, v.Z + correction * n.Z);
    }

    public Flight Simulate(NadeKind kind, ThrowInput input, bool recordPath = false, Action<FlightStep>? observe = null,
        float? diagnosticEyeHeight = null)
    {
        Simulations++;
        if (!SolveRequest.Finite(input.Feet) || !float.IsFinite(input.Pitch) || input.Pitch is < -89 or > 89
            || !float.IsFinite(input.Yaw) || input.Strength is not (0 or .5f or 1))
            throw new ArgumentException("Invalid throw input");
        var launch = Launch(input);
        if (launch is null) return new(false, "blocked_motion", input.Feet, 0, 0, input.Feet, Vector3.Zero);
        if (diagnosticEyeHeight.HasValue) launch = launch with { Eye = input.Feet + Vector3.UnitZ * diagnosticEyeHeight.Value };
        return Release(kind, launch, input.Pitch, input.Yaw, input.Strength, recordPath, observe);
    }

    // Interactive practice already has a simulated body state; no calibrated action template is involved.
    public Flight SimulateLaunch(NadeKind kind, MotionLaunch launch, float pitch, float yaw, float strength,
        bool recordPath = false, Action<FlightStep>? observe = null)
    {
        if (!SolveRequest.Finite(launch.Center) || !SolveRequest.Finite(launch.Eye) || !SolveRequest.Finite(launch.Velocity)
            || !float.IsFinite(pitch) || pitch is < -89 or > 89 || !float.IsFinite(yaw) || strength is not (0 or .5f or 1))
            throw new ArgumentException("Invalid practice launch");
        Simulations++;
        return Release(kind, launch, pitch, yaw, strength, recordPath, observe);
    }

    Flight Release(NadeKind kind, MotionLaunch launch, float pitch, float yaw, float strength,
        bool recordPath, Action<FlightStep>? observe)
    {
        var forward = Forward(pitch, yaw);
        var releaseTrace = Trace(launch.Center, launch.Eye + Vector3.UnitZ * (12 * strength - 12) + forward * 16, 2.02f);
        var velocity = forward * Speed(strength) + launch.Velocity * 1.25f;
        return SimulateFlight(kind, releaseTrace.End, velocity, recordPath, observe, releaseTrace.StartSolid);
    }

    // Differential diagnosis only: provide the observed launch once, then run
    // independently. Never feed subsequent live states back into prediction.
    public Flight SimulateFromRelease(NadeKind kind, Vector3 position, Vector3 velocity, Action<FlightStep>? observe = null)
    {
        Simulations++;
        if (!SolveRequest.Finite(position) || !SolveRequest.Finite(velocity)) throw new ArgumentException("Nonfinite launch");
        return SimulateFlight(kind, position, velocity, false, observe, false);
    }

    // Jump stash measurements vary by a 1/32 u position quantum and ~0.122 u/s
    // inherited velocity across captures. Test both signs independently; a single
    // calibrated point can otherwise accept a different face of a sharp edge.
    public IEnumerable<Flight> JumpLaunchPrecision(NadeKind kind, ThrowInput input, Flight nominal)
    {
        if (!ThrowSequence.Jumps(input.Motion)) yield break;
        foreach (float z in new[] { -1f / 32, 1f / 32 })
            foreach (float vz in new[] { -.125f, .125f })
                yield return SimulateFromRelease(kind, nominal.ReleasePosition + Vector3.UnitZ * z,
                    nominal.ReleaseVelocity + Vector3.UnitZ * vz);
    }

    private Flight SimulateFlight(NadeKind kind, Vector3 position, Vector3 velocity, bool recordPath,
        Action<FlightStep>? observe, bool startSolid)
    {
        var release = position;
        var releaseVelocity = velocity;
        List<Vector3>? path = recordPath ? [position] : null;
        int bounces = 0;
        bool stopped = false;
        float stillSince = -1;
        Flight End(bool success, string reason, float seconds)
        {
            observe?.Invoke(new((int)MathF.Round(seconds * 128), seconds, "end:" + reason, position, velocity, bounces));
            return new(success, reason, position, seconds, bounces, release, releaseVelocity, path?.ToArray());
        }
        observe?.Invoke(new(0, 0, "release", position, velocity, 0));
        if (startSolid) return End(false, "release_start_solid", 0);
        float slope = MathF.Cos(settings.MolotovMaxSlope * MathF.PI / 180);
        int maximumSteps = (int)(settings.MaxFlightSeconds * 128);
        bool timed = kind is NadeKind.He or NadeKind.Flash;
        if (timed) maximumSteps = Math.Min(maximumSteps, TimedFuseSteps);
        bool endpointOnly = !recordPath && observe is null;
        int regionUntil = 0;
        int clearUntil = 0;
        for (int step = 1; step <= maximumSteps; step++)
        {
            float time = step * Dt;
            if (!stopped)
            {
                if (step > regionUntil)
                {
                    // Bound every substep, including the apex, using the same float arithmetic.
                    // A clear region certifies the integrated positions without per-step sweeps.
                    regionUntil = Math.Min(step + 15, maximumSteps);
                    var next = position; var nextVelocity = velocity;
                    var min = position; var max = position;
                    for (int i = step; i <= regionUntil; i++)
                    {
                        next += GravityStep(ref nextVelocity, settings.Gravity * settings.GravityScale, Dt);
                        min = Vector3.Min(min, next); max = Vector3.Max(max, next);
                    }
                    int count = regionUntil - step + 1;
                    int clear = world.IsProjectileRegionEmpty(min, max) ? count : 0;
                    if (clear == 0 && endpointOnly)
                    {
                        // The free-flight polyline deviates from its chord by at most g*t²/8,
                        // plus float integration error. The region spans at most 16 substeps.
                        float seconds = count * Dt;
                        float sag = settings.Gravity * settings.GravityScale * seconds * seconds / 8;
                        var bound = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max));
                        float rounding = .03125f + MathF.Max(bound.X, MathF.Max(bound.Y, bound.Z)) / 32768;
                        var prefix = world.TraceClearProjectileSteps(position, next, sag + rounding, count);
                        if (prefix.HasValue) Sweeps++;
                        clear = prefix.GetValueOrDefault();
                    }
                    clearUntil = step + clear - 1;
                    if (endpointOnly && clear > 0 && (timed || CanAdvanceThroughThink(kind, velocity, stillSince, clearUntil)))
                    {
                        if (clear == count)
                        {
                            position = next;
                            velocity = nextVelocity;
                        }
                        else
                        {
                            for (int i = 0; i < clear; i++)
                                position += GravityStep(ref velocity, settings.Gravity * settings.GravityScale, Dt);
                        }
                        step = clearUntil;
                        if (timed && step == TimedFuseSteps) return End(true, "fuse_proxy", TimedFuseSeconds);
                        continue;
                    }
                }
                var displacement = GravityStep(ref velocity, settings.Gravity * settings.GravityScale, Dt);
                if (step <= clearUntil) position += displacement;
                else
                {
                    float remaining = Dt;
                    // Bound repeated contacts; fail closed instead of tunnelling through geometry.
                    for (int contact = 0; contact < 4; contact++)
                    {
                        var sweepStart = position;
                        var sweepEnd = position + displacement;
                        var hit = Trace(sweepStart, sweepEnd);
                        if (hit.StartSolid) return End(false, "flight_start_solid", time);
                        position = hit.End;
                        if (!hit.Hit) break;
                        bounces++;
                        observe?.Invoke(new(step, time, "contact", position, velocity, bounces, hit, sweepStart, sweepEnd));
                        path?.Add(position);
                        if (kind == NadeKind.Molotov && hit.Normal.Z >= slope)
                            return End(true, "slope_contact_proxy", time);
                        velocity = Clip(velocity, hit.Normal) * settings.Elasticity;
                        float speedSquared = velocity.LengthSquared();
                        if (hit.Normal.Z > .7f || hit.Normal.Z > .1f && speedSquared < 400)
                        {
                            if (speedSquared > 96000)
                            {
                                float incidence = Vector3.Dot(Vector3.Normalize(velocity), hit.Normal);
                                if (incidence > .5f) velocity *= 1.5f - incidence;
                            }
                            if (speedSquared < 400) stopped = true;
                        }
                        if (bounces >= 22) stopped = true;
                        if (stopped) { velocity = Vector3.Zero; break; }
                        // Contact separation is already included in the sweep fraction.
                        // A post-impact push would change the remaining flight time.
                        remaining *= 1 - hit.Fraction;
                        if (remaining < 1e-6f) break;
                        if (contact == 3) return End(false, "contact_budget_exhausted", time);
                        displacement = velocity * remaining;
                    }
                }
            }
            observe?.Invoke(new(step, time, "step", position, velocity, bounces));
            if (step % 4 == 0) path?.Add(position);
            // Model 64 Hz Think dispatch; HE/flash schedule 0.2 s rounded to 13 ticks.
            // Live scheduling/creation phase remains a separate conformance requirement.
            if (step % 2 != 0) continue;
            if (timed && step == TimedFuseSteps)
                return End(true, "fuse_proxy", time);
            if (kind == NadeKind.Smoke && velocity.Length() <= .1f && time >= 1.188f)
                return End(true, "smoke_rest_proxy", time);
            if (kind == NadeKind.Molotov)
            {
                if (velocity.LengthSquared() > 25) stillSince = -1;
                else if (stillSince < 0) stillSince = time;
                if (time > settings.MolotovFuse || stillSince >= 0 && time - stillSince > .5f)
                {
                    var floor = Trace(position, position - Vector3.UnitZ * 128, .05f);
                    if (floor.Hit && !floor.StartSolid && floor.Normal.Z >= slope)
                    {
                        path?.Add(position);
                        position = floor.End + floor.Normal * 2;
                        return End(true, "air_ground_proxy", time);
                    }
                    return End(false, "molotov_no_ground", time);
                }
            }
        }
        return End(false, "flight_horizon_exhausted", settings.MaxFlightSeconds);
    }

    private bool CanAdvanceThroughThink(NadeKind kind, Vector3 velocity, float stillSince, int lastStep)
    {
        // Horizontal velocity is constant before contact. Either component above 5 u/s
        // rules out both rest thresholds throughout this certified clear prefix.
        if (MathF.Abs(velocity.X) <= 5 && MathF.Abs(velocity.Y) <= 5) return false;
        return kind == NadeKind.Smoke || (stillSince < 0 && lastStep * Dt <= settings.MolotovFuse);
    }
}
