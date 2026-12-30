using System.Numerics;
using Cs2Grenades.Geometry;
using System.Text.Json.Serialization;

namespace Cs2Grenades;

public enum NadeKind { Molotov, He, Flash, Smoke }

// A is the preparation position; moving actions start here before releasing.
public sealed record SolveRequest
{
    [JsonRequired] public Float3 A { get; init; }
    [JsonRequired] public Float3 B { get; init; }
    public float OriginRadius { get; init; } = 48;
    public float TargetRadius { get; init; } = 48;
    public float? FallbackTargetRadius { get; init; }
    public int MaxEvaluationsPerKind { get; init; } = 384;
    public string? SearchPreset { get; init; }
    public int MaxSolutionsPerKind { get; init; } = 3;
    public string Objective { get; init; } = "balanced";
    public NadeKind[] Kinds { get; init; } = Enum.GetValues<NadeKind>();
    public float[] Strengths { get; init; } = [1, .5f, 0];
    public bool[] Stances { get; init; } = [false, true];
    public Float3[] TargetPolygon { get; init; } = [];
    public bool PreferLandmarks { get; init; } = true;
    public string[] Motions { get; init; } = ["still"];
    public string TargetMode { get; init; } = "landing";
    internal bool RequireMolotovContact { get; init; }
    internal bool UseTimedThrowSeeds { get; init; }
    internal bool EndpointOnly { get; init; }
    public string SearchMode { get; init; } = "forward";

    public void Validate()
    {
        if (!Finite(A.ToVector3()) || !Finite(B.ToVector3())
            || !float.IsFinite(OriginRadius) || OriginRadius < 0 || OriginRadius > 512
            || !float.IsFinite(TargetRadius) || TargetRadius <= 0 || TargetRadius > 512
            || FallbackTargetRadius is { } fallback && (!float.IsFinite(fallback) || fallback < TargetRadius || fallback > 512)
            || MaxEvaluationsPerKind is < 1 or > 1048576 || MaxSolutionsPerKind is < 1 or > 256
            || Objective is not ("balanced" or "fastest" or "mostBounces" or "fewestBounces" or "accurate" or "farthest")
            || Kinds is null || Kinds.Length == 0 || Kinds.Any(k => !Enum.IsDefined(k))
            || Kinds.Distinct().Count() != Kinds.Length
            || Strengths is null || Strengths.Length == 0 || Strengths.Length > 3 || Strengths.Any(s => s is not (0 or .5f or 1)) || Strengths.Distinct().Count() != Strengths.Length
            || Stances is null || Stances.Length == 0 || Stances.Length > 2 || Stances.Distinct().Count() != Stances.Length
            || Motions is null || Motions.Length == 0 || Motions.Distinct().Count() != Motions.Length || Motions.Any(m => m is not ("still" or "jump" or "run" or "runJump"))
            || TargetMode is not ("landing" or "fire" or "smoke")
            || SearchMode is not ("forward" or "reverse")
            || TargetMode == "fire" && Kinds.Any(k => k != NadeKind.Molotov)
            || TargetMode == "smoke" && Kinds.Any(k => k != NadeKind.Smoke)
            || TargetPolygon is null || TargetPolygon.Length > 16 || TargetPolygon.Any(p => !Finite(p.ToVector3())))
            throw new ArgumentException("Invalid finite positions, radii, kinds or search budget");
        if (TargetPolygon.Length > 0) _ = new TargetArea(TargetPolygon);
    }

    public static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    public int CompareCandidates(float error, float seconds, int bounces, float otherError, float otherSeconds, int otherBounces)
    {
        bool legal = error <= TargetRadius, otherLegal = otherError <= TargetRadius;
        if (legal != otherLegal) return legal ? -1 : 1;
        return legal ? CompareMetrics(error, seconds, bounces, otherError, otherSeconds, otherBounces) : error.CompareTo(otherError);
    }

    int CompareMetrics(float error, float seconds, int bounces, float otherError, float otherSeconds, int otherBounces)
    {
        int order = Objective switch
        {
            "fastest" => seconds.CompareTo(otherSeconds),
            "mostBounces" => otherBounces.CompareTo(bounces),
            "fewestBounces" => bounces.CompareTo(otherBounces),
            _ => 0
        };
        return order != 0 ? order : error.CompareTo(otherError);
    }

    public int CompareSolutions(Solution a, Solution b)
    {
        int order = a.RelaxedTarget.CompareTo(b.RelaxedTarget);
        if (order != 0) return order;
        if (Objective == "farthest" && (order = Vector3.DistanceSquared(b.Feet.ToVector3(), B.ToVector3()).CompareTo(Vector3.DistanceSquared(a.Feet.ToVector3(), B.ToVector3()))) != 0) return order;
        if (Objective == "balanced")
        {
            if (SearchMode != "reverse" && (order = a.OriginShift.CompareTo(b.OriginShift)) != 0) return order;
            if (PreferLandmarks && (order = (b.Landmark is not null).CompareTo(a.Landmark is not null)) != 0) return order;
            if (PreferLandmarks && (order = Nullable.Compare(b.AimTolerance, a.AimTolerance)) != 0) return order;
        }
        order = CompareMetrics(a.Error, a.Seconds, a.Bounces, b.Error, b.Seconds, b.Bounces);
        return order != 0 ? order : a.OriginShift.CompareTo(b.OriginShift);
    }
}

public sealed record PhysicsSettings
{
    public float Gravity { get; init; } = 800;
    public float GravityScale { get; init; } = .4f;
    // Explicit assumed weapon VData, not claimed to be read from this installation.
    public float WeaponThrowVelocity { get; init; } = 750;
    public float Elasticity { get; init; } = .45f;
    public float MolotovFuse { get; init; } = 2;
    public float MolotovMaxSlope { get; init; } = 30;
    public float MaxFlightSeconds { get; init; } = 20;

    public void Validate()
    {
        if (!float.IsFinite(Gravity) || Gravity is <= 0 or > 4000
            || !float.IsFinite(GravityScale) || GravityScale is <= 0 or > 2
            || !float.IsFinite(WeaponThrowVelocity) || WeaponThrowVelocity is <= 0 or > 2000
            || !float.IsFinite(Elasticity) || Elasticity is < 0 or > .9f
            || !float.IsFinite(MolotovFuse) || MolotovFuse is <= 0 or > 10
            || !float.IsFinite(MolotovMaxSlope) || MolotovMaxSlope is < 0 or > 90
            || !float.IsFinite(MaxFlightSeconds) || MaxFlightSeconds is < 2 or > 20)
            throw new ArgumentException("Invalid physics settings");
    }
}

public readonly record struct ThrowInput(Vector3 Feet, float Pitch, float Yaw, float Strength, bool Crouch)
{
    public string Motion { get; init; } = "still";
    public int RunTicks { get; init; }
    public string MoveDirection { get; init; } = "forward";
}
public sealed record Flight(bool Detonated, string EndReason, Vector3 Position, float Seconds,
    int Bounces, Vector3 ReleasePosition, Vector3 ReleaseVelocity, Vector3[]? Path = null)
{
    public float FlightTicks => Seconds / GrenadePhysics.TickInterval;
}
public sealed record Solution(Float3 Feet, float Pitch, float Yaw, float Strength, bool Crouch,
    Float3 ReleasePosition, Float3 ReleaseVelocity, Float3 DetonationPosition, float Error,
    float Seconds, int Bounces, string EndReason, Float3[] Path)
{
    public float FlightTicks => Seconds / GrenadePhysics.TickInterval;
    public string Motion { get; init; } = "still";
    public int RunTicks { get; init; }
    public string MoveDirection { get; init; } = "forward";
    public Float3 PawnVelocity { get; init; }
    public Float3[] ApproachPath { get; init; } = [];
    public Float3[] FireArea { get; init; } = [];
    public string TargetMode { get; init; } = "landing";
    public float OriginShift { get; init; }
    public bool RelaxedTarget { get; init; }
    public AimLandmark? Landmark { get; init; }
    public float? AimTolerance { get; init; }
}
public sealed record AimLandmark(string Type, Float3 Position, Float3 Eye, float AdjustmentDegrees);
public sealed record KindResult(NadeKind Kind, string Status, int Evaluations, int CacheHits,
    long Sweeps, double Milliseconds, float? NearestMiss, AttemptSummary? NearestAttempt, Solution[] Solutions);
public sealed record AttemptSummary(Float3 Feet, float Pitch, float Yaw, float Strength, bool Crouch, Float3 Endpoint)
{
    public string Motion { get; init; } = "still";
    public int RunTicks { get; init; }
    public string MoveDirection { get; init; } = "forward";
}

public interface IThrowWorld
{
    IReadOnlyList<MotionProfile> MotionProfiles => [];
    ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent);
    ProjectileTrace SmokeSweep(Vector3 from, Vector3 to) => Sweep(from, to, .5f);
    bool SmokeCellClear(Vector3 center, float halfExtent) => !Sweep(center, center, halfExtent).Hit;
    // Includes the flight hull and contact margin around all positions in these bounds.
    bool IsProjectileRegionEmpty(Vector3 min, Vector3 max) => false;
    // One chord sweep certifies an initial number of clear substeps; null means no sweep was issued.
    int? TraceClearProjectileSteps(Vector3 from, Vector3 to, float deviation, int steps) => null;
    bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet);
    bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch);
    float EyeHeight(Vector3 feet, bool crouch) => crouch ? 46 : 64;
    bool CanMoveBody(Vector3 from, Vector3 to, bool crouch) => !Sweep(from + Vector3.UnitZ * (crouch ? 27 : 36), to + Vector3.UnitZ * (crouch ? 27 : 36), 16).Hit;
}

// This is a normal-space contact margin, not an enlarged cube or a post-impact shove.
public sealed class ArenaThrowWorld(Source2MapArena arena, float contactOffset = .03125f, IReadOnlyList<MotionProfile>? motionProfiles = null) : IThrowWorld
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int, int, int), float> topology = new();
    readonly object topologyGate = new();
    public IReadOnlyList<MotionProfile> MotionProfiles => motionProfiles ?? [];
    public bool CanMoveBody(Vector3 from, Vector3 to, bool crouch) => !arena.TracePawn(from, to, crouch).Hit;
    public float EyeHeight(Vector3 feet, bool crouch)
    {
        float Sample(int x, int y, int top, int bottom)
        {
            var key = (x, y, top, bottom);
            if (topology.TryGetValue(key, out float z)) return z;
            lock (topologyGate)
            {
                if (topology.Count >= 65536) topology.Clear();
                return topology.GetOrAdd(key, k => arena.GroundTopologySample(k.Item1, k.Item2, k.Item3, k.Item4));
            }
        }
        return GroundEye.Quantize((crouch ? 46 : 64) - GroundEye.Offset(feet, Sample));
    }
    public ProjectileTrace Sweep(Vector3 from, Vector3 to, float halfExtent) => arena.TraceStaticProjectile(from, to, halfExtent, contactOffset);
    public ProjectileTrace SmokeSweep(Vector3 from, Vector3 to) => arena.TraceSmokeSpace(from, to);
    public bool SmokeCellClear(Vector3 center, float halfExtent) => !arena.TraceSmokeSpace(center, center, halfExtent).Hit;
    public bool IsProjectileRegionEmpty(Vector3 min, Vector3 max) => arena.IsProjectileRegionEmpty(min, max, 3 + contactOffset);
    public int? TraceClearProjectileSteps(Vector3 from, Vector3 to, float deviation, int steps)
    {
        // Include the SAT contact margin in the raw box so that starting inside
        // this envelope also prevents skipping. Resolve the contact substep normally.
        float extent = 2 + deviation + contactOffset;
        // A surface sweep can start wholly inside a hull. Native-size substeps that
        // round to zero length use a solid-volume overlap in TraceStaticProjectile.
        if (!arena.IsProjectileRegionEmpty(from, from, extent)) return null;
        var hit = arena.TraceStaticProjectile(from, to, extent);
        if (hit.StartSolid) return 0;
        return hit.Hit ? Math.Max(0, (int)(steps * hit.Fraction) - 1) : steps;
    }
    public bool TryOrigin(Vector3 near, bool crouch, out Vector3 feet) =>
        arena.TryPawnGround(near, crouch, out feet);
    public bool CanReachOrigin(Vector3 from, Vector3 to, bool crouch) =>
        Vector3.DistanceSquared(from, to) < 1 || arena.CanWalkBody(from, to, crouch, margin: 0);
}
