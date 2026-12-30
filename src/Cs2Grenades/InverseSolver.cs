using System.Diagnostics;
using System.Numerics;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed class InverseSolver
{
    private readonly IThrowWorld world;
    private readonly GrenadePhysics physics;

    public InverseSolver(IThrowWorld world, PhysicsSettings settings)
    {
        settings.Validate();
        this.world = world;
        physics = new(world, settings);
    }

    public PhysicsSettings Settings => physics.Settings;
    public long Simulations => physics.Simulations;
    public KindResult[] Solve(SolveRequest request, CancellationToken cancel = default, Action<int, float?, Solution[]>? progress = null, int searchOffset = 0, int searchStride = 1, IReadOnlyList<ThrowInput>? proposals = null)
    {
        request.Validate();
        if (request.SearchMode != "forward") throw new ArgumentException("全图反查需要工作台的地图站位索引");
        return request.Kinds.Select(kind => {
            bool timedBot = request.UseTimedThrowSeeds && kind is NadeKind.He or NadeKind.Flash
                && request.Motions is ["still"] && request.TargetMode == "landing" && request.TargetPolygon.Length == 0;
            if (timedBot && proposals is not { Count: > 0 } && !cancel.IsCancellationRequested && OutsideTimedRange(request))
            {
                var timer = Stopwatch.StartNew();
                string status = Origins(request).Count == 0 ? "no_valid_origin" : "no_candidate_within_budget";
                progress?.Invoke(0, null, []);
                return new KindResult(kind, status, 0, 0, 0, timer.Elapsed.TotalMilliseconds, null, null, []);
            }
            // The two online smoke stages change only the allowed feet. An identical
            // stationary input has the same flight and target score in both stages.
            bool sameSmokeTarget = request.EndpointOnly && request.TargetMode == "smoke"
                && request.Motions is ["still"] && request.FallbackTargetRadius is null;
            Dictionary<ThrowInput, (Flight Flight, float Error)>? previousCache = null;
            List<SolveRequest> stages = [request with { OriginRadius = 0 }];
            if (request.OriginRadius > 0) stages.Add(request);
            if (request.FallbackTargetRadius is { } relaxed && relaxed > request.TargetRadius)
                stages.Add(request with { TargetRadius = relaxed });
            int used = 0, hits = 0; long sweeps = 0; double elapsed = 0; float? nearest = null; KindResult? result = null;
            for (int i = 0; i < stages.Count && used < request.MaxEvaluationsPerKind && !cancel.IsCancellationRequested; i++)
            {
                var stage = stages[i] with { MaxEvaluationsPerKind = Math.Max(1, (request.MaxEvaluationsPerKind - used) / (stages.Count - i)) };
                int previous = used;
                bool isRelaxed = stage.TargetRadius > request.TargetRadius;
                Solution[] Mark(Solution[] found) => found.Select(s => s with { RelaxedTarget = isRelaxed }).ToArray();
                Dictionary<ThrowInput, (Flight Flight, float Error)> cache = [];
                result = SolveKind(stage, Origins(stage), kind, cancel, progress is null ? null :
                    (count, miss, found) => progress(previous+count, miss, Mark(found)), searchOffset, searchStride, proposals, cache, previousCache);
                if (timedBot || sameSmokeTarget) previousCache = cache;
                used += result.Evaluations; hits += result.CacheHits; sweeps += result.Sweeps; elapsed += result.Milliseconds;
                if (result.NearestMiss is { } miss) nearest = Math.Min(nearest ?? miss, miss);
                result = result with { Solutions = Mark(result.Solutions) };
                if (result.Solutions.Length > 0) break;
            }
            return (result ?? new(kind,"cancelled",0,0,0,0,null,null,[])) with { Evaluations=used, CacheHits=hits, Sweeps=sweeps, Milliseconds=elapsed, NearestMiss=nearest };
        }).ToArray();
    }

    private bool OutsideTimedRange(SolveRequest request)
    {
        var a = request.A; var b = request.B;
        double dx = (double)b.X - a.X, dy = (double)b.Y - a.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double scale = Math.Max(Math.Max(Math.Abs(a.X), Math.Abs(a.Y)), Math.Max(Math.Abs(b.X), Math.Abs(b.Y)));
        // Cover the .05 origin slack and accumulated single-precision position error
        // over 208 substeps and up to 22 contacts, including at large coordinates.
        double padding = 1 + (scale + distance) / 8192;
        return distance > physics.MaxTimedHorizontalRange(request.Strengths.Max()) + request.OriginRadius
            + (request.FallbackTargetRadius ?? request.TargetRadius) + padding;
    }

    private List<(Vector3 Feet, bool Crouch)> Origins(SolveRequest request)
    {
        List<(Vector3 Feet, bool Crouch)> origins = [];
        var a = request.A.ToVector3();
        // Nine spatial proposals, independent of map/NAV size. Ground and body sweeps
        // reject invalid layers and require a local walk from the grounded A anchor.
        foreach (bool crouch in request.Stances)
        {
            if (!world.TryOrigin(a, crouch, out var anchor)) continue;
            for (int i = 0; i < (request.OriginRadius == 0 ? 1 : 25); i++)
            {
                float angle = (i - 1) * MathF.Tau / 8;
                float radius = i == 0 ? 0 : request.OriginRadius * ((i-1)/8+1) / 3;
                var near = a + new Vector3(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, 0);
                if (!world.TryOrigin(near, crouch, out var feet)
                    || Vector3.Distance(feet, a) > request.OriginRadius + .05f
                    || !world.CanReachOrigin(anchor, feet, crouch)) continue;
                if (!origins.Contains((feet, crouch))) origins.Add((feet, crouch));
            }
        }
        return origins;
    }

    private KindResult SolveKind(SolveRequest request, List<(Vector3 Feet, bool Crouch)> origins, NadeKind kind,
        CancellationToken cancel, Action<int, float?, Solution[]>? progress, int searchOffset, int searchStride, IReadOnlyList<ThrowInput>? proposals,
        Dictionary<ThrowInput, (Flight Flight, float Error)> cache, Dictionary<ThrowInput, (Flight Flight, float Error)>? previousCache)
    {
        var timer = Stopwatch.StartNew();
        long initialSweeps = physics.Sweeps;
        var area = request.TargetPolygon.Length > 0 ? new TargetArea(request.TargetPolygon) : null;
        var metric = new TargetMetric(request, world);
        var target = area?.Seed(searchOffset) ?? request.B.ToVector3();
        List<(ThrowInput Input, Flight Flight, float Error)> beam = [];
        List<Solution> solutions = [];
        int evaluations = 0, cacheHits = 0, reused = 0;
        int evaluationLimit = request.MaxEvaluationsPerKind;
        float? nearest = null;
        bool Enough() => cancel.IsCancellationRequested || evaluations >= evaluationLimit
            || request.Objective == "balanced" && solutions.Count >= request.MaxSolutionsPerKind;
        int Compare((Flight Flight, float Error) a, (Flight Flight, float Error) b) =>
            request.CompareCandidates(a.Error, a.Flight.Seconds, a.Flight.Bounces, b.Error, b.Flight.Seconds, b.Flight.Bounces);

        (Flight Flight, float Error)? Evaluate(ThrowInput raw)
        {
            var input = raw with { Pitch = MathF.Round(Math.Clamp(raw.Pitch, -89, 89), 4),
                Yaw = MathF.Round(((raw.Yaw + 180) % 360 + 360) % 360 - 180, 4) };
            if (cache.TryGetValue(input, out var cached)) { cacheHits++; return cached; }
            if (Enough()) return null;
            Flight flight;
            float? priorSmokeError = null;
            if (previousCache is not null && previousCache.TryGetValue(input, out var prior))
            {
                cacheHits++;
                reused++;
                flight = prior.Flight;
                if (kind == NadeKind.Smoke) priorSmokeError = prior.Error;
            }
            else flight = physics.Simulate(kind, input);
            evaluations++;
            // Never accept a near pass, wall impact or truncated rollout as an endpoint.
            float nominalError = priorSmokeError ?? metric.Error(flight), error = nominalError;
            if (error <= request.TargetRadius && ThrowSequence.Jumps(input.Motion))
            {
                if (request.MaxEvaluationsPerKind - evaluations < 4) error = float.PositiveInfinity;
                else foreach (var perturbed in physics.JumpLaunchPrecision(kind, input, flight))
                {
                    evaluations++;
                    error = MathF.Max(error, metric.Error(perturbed));
                    if (error > request.TargetRadius) break;
                }
            }
            cache[input] = (flight, error);
            if (!float.IsFinite(error)) return (flight, error);
            nearest = nearest is null ? error : MathF.Min(nearest.Value, error);
            int basin = beam.FindIndex(b => b.Input.Motion == input.Motion && b.Input.RunTicks == input.RunTicks && b.Input.MoveDirection == input.MoveDirection && b.Input.Crouch == input.Crouch && b.Input.Strength == input.Strength
                && Vector3.DistanceSquared(b.Input.Feet, input.Feet) < 16
                && MathF.Abs(b.Input.Pitch - input.Pitch) < 6
                && MathF.Abs(MathF.IEEERemainder(b.Input.Yaw - input.Yaw, 360)) < 6);
            if (basin < 0) beam.Add((input, flight, error));
            else if (Compare((flight, error), (beam[basin].Flight, beam[basin].Error)) < 0) beam[basin] = (input, flight, error);
            beam.Sort((a, b) => Compare((a.Flight, a.Error), (b.Flight, b.Error)));
            // Keep separate strength basins: weak direct throws must not evict every
            // stronger bounce seed merely because their first endpoint is closer.
            int sameStrength = 0, lastSameStrength = 0;
            for (int i = 0; i < beam.Count; i++)
            {
                var b = beam[i];
                if (b.Input.Strength == input.Strength && b.Input.Motion == input.Motion && b.Input.MoveDirection == input.MoveDirection
                    && b.Input.Crouch == input.Crouch && b.Flight.Bounces == flight.Bounces)
                { sameStrength++; lastSameStrength = i; }
            }
            if (sameStrength > 4) beam.Remove(beam[lastSameStrength]);
            bool updated = false;
            if (error <= request.TargetRadius)
            {
                int similar = solutions.FindIndex(s =>
                    Vector3.DistanceSquared(s.Feet.ToVector3(), input.Feet) < 16
                    && s.Bounces == flight.Bounces && s.Motion == input.Motion && s.RunTicks == input.RunTicks && s.MoveDirection == input.MoveDirection && s.Crouch == input.Crouch && s.Strength == input.Strength
                    && MathF.Abs(s.Pitch - input.Pitch) < 3
                    && MathF.Abs(MathF.IEEERemainder(s.Yaw - input.Yaw, 360)) < 3);
                var incumbent = similar >= 0 ? solutions[similar] : solutions.Count >= request.MaxSolutionsPerKind ? solutions[^1] : null;
                if (incumbent is null || request.CompareCandidates(nominalError, flight.Seconds, flight.Bounces, incumbent.Error, incumbent.Seconds, incumbent.Bounces) < 0)
                {
                    // The first flight already passed the target metric. Only the workbench needs a replay.
                    var traced = request.EndpointOnly ? flight : physics.Simulate(kind, input, recordPath: true);
                    var solution = new Solution(Float3.From(input.Feet), input.Pitch, input.Yaw, input.Strength, input.Crouch,
                        Float3.From(traced.ReleasePosition), Float3.From(traced.ReleaseVelocity), Float3.From(traced.Position),
                        nominalError, traced.Seconds, traced.Bounces, traced.EndReason,
                        traced.Path is { } path ? path.Append(traced.Position).Select(Float3.From).ToArray() : [])
                    { Motion = input.Motion, RunTicks = input.RunTicks, MoveDirection = input.MoveDirection, OriginShift = Vector3.Distance(input.Feet, request.A.ToVector3()), PawnVelocity = Float3.From(physics.Launch(input)!.Velocity),
                        ApproachPath = request.EndpointOnly ? [] : physics.Launch(input)!.Path.Select(Float3.From).ToArray(),
                        TargetMode = request.TargetMode,
                        FireArea = !request.EndpointOnly && request.TargetMode == "fire"
                            ? metric.Spread(traced.Position).Select(Float3.From).ToArray() : [] };
                    if (similar < 0) solutions.Add(solution); else solutions[similar] = solution;
                    solutions.Sort(request.CompareSolutions);
                    if (solutions.Count > request.MaxSolutionsPerKind) solutions.RemoveAt(solutions.Count - 1);
                    updated = true;
                }
            }
            if (evaluations % 32 == 0 || updated) progress?.Invoke(evaluations - reused, nearest, solutions.ToArray());
            return (flight, error);
        }

        if (proposals is not null)
            foreach (var proposal in proposals.Take(Math.Min(64, request.MaxEvaluationsPerKind / 4)))
            {
                if (Enough()) break;
                if (!origins.Any(o => o.Feet == proposal.Feet && o.Crouch == proposal.Crouch)
                    || !request.Strengths.Contains(proposal.Strength) || !request.Motions.Contains(proposal.Motion))
                    throw new ArgumentException("Proposal violates query constraints");
                Evaluate(proposal);
            }

        // Keep the majority of each stage for indirect throws and local refinement.
        if (request.UseTimedThrowSeeds && !Enough())
        {
            int allowance = Math.Clamp(request.MaxEvaluationsPerKind / 6, 1, 32);
            int directLimit = Math.Max(1, allowance / 3);
            var analytic = new TimedThrowSeeds(world, physics, origins, request.Strengths, target);
            foreach (var seed in analytic.Direct(request.TargetRadius).Take(directLimit))
            {
                Evaluate(seed);
                if (Enough()) break;
            }
            if (!Enough())
                foreach (var seed in analytic.OneContact(request.TargetRadius, cancel).Take(allowance - evaluations))
                {
                    Evaluate(seed);
                    if (Enough()) break;
                }
        }

        // Interleave seed families across positions/stances/strengths. A low budget must
        // not be consumed by one position's fine angular grid. No all-map angle polling.
        float[] heights = request.TargetMode == "smoke" ? [0, 100, 200, SmokeCoverage.MaxDrop] : [0];
        var seedSets = Enough() ? [] : heights.SelectMany(z => origins.SelectMany(o => request.Motions.SelectMany(m => ThrowSequence.Variants(world.MotionProfiles, m, o.Crouch)
            .SelectMany(t => request.Strengths.Select(s => Seeds(o.Feet, o.Crouch, s, target + Vector3.UnitZ * z, kind, m, t.RunTicks, t.MoveDirection).ToArray()))))).ToArray();
        int seedBudget = Math.Min(request.MaxEvaluationsPerKind, Math.Max(12, request.MaxEvaluationsPerKind / 3));
        int directBudget = Math.Max(1, seedBudget * 3 / 4);
        for (int family = 0; family < 8 && evaluations < directBudget && !Enough(); family++)
            foreach (var seeds in seedSets)
            {
                if (family < seeds.Length) Evaluate(seeds[family]);
                if (evaluations >= directBudget || Enough()) break;
            }
        if (!Enough())
            foreach (var seed in BounceSeeds(origins, target, kind, request.Strengths).Where(_ => request.Motions.Contains("still")))
            {
                Evaluate(seed);
                if (evaluations >= seedBudget || Enough()) break;
            }
        for (int band = 0; band < 21 && evaluations < seedBudget && !Enough(); band++)
            for (int yawBand = 0; yawBand <= 24; yawBand++)
            {
                if ((band * 25 + yawBand) % searchStride != searchOffset % searchStride) continue;
                float pitch = -8 + (band % 2 == 0 ? band / 2 * 8 : -(band + 1) / 2 * 8);
                float yawOffset = yawBand % 2 == 0 ? yawBand / 2f * .5f : -(yawBand + 1) / 2f * .5f;
                foreach (var seeds in seedSets)
                {
                    Evaluate(seeds[0] with { Pitch = pitch, Yaw = seeds[0].Yaw + yawOffset });
                    if (evaluations >= seedBudget || Enough()) break;
                }
                if (evaluations >= seedBudget || Enough()) break;
            }

        // Bounded multistart pattern search is robust to collision discontinuities, unlike
        // differentiating through bounce identities. Refine the best distinct basins.
        HashSet<ThrowInput> refined = [];
        void RefineBeam(int budget)
        {
            int end = Math.Min(request.MaxEvaluationsPerKind, evaluations + budget);
            var starts = beam.Where(b => !refined.Contains(b.Input)).GroupBy(b => (b.Input.Strength, b.Input.Motion, b.Input.MoveDirection, b.Input.Crouch, b.Flight.Bounces)).SelectMany(g => g.Take(2)).ToArray();
            Array.Sort(starts, (a, b) => Compare((a.Flight, a.Error), (b.Flight, b.Error)));
            for (int index = 0; index < starts.Length && evaluations < end && !Enough(); index++)
            {
                var current = starts[index];
                refined.Add(current.Input);
                float pitchStep = current.Error < 64 ? .5f : 8, yawStep = current.Error < 64 ? .5f : 10, originStep = request.OriginRadius / 4;
                int limit = Math.Min(end, evaluations + Math.Max(8, (end - evaluations) / (starts.Length - index)));
                for (int iteration = 0; iteration < 48 && evaluations < limit && !Enough() && pitchStep >= .0078125f; iteration++)
                {
                    var before = current;
                    if (request.TargetMode == "landing" && current.Error < 64 && evaluations + 3 < limit)
                    {
                        var p = Evaluate(current.Input with { Pitch = current.Input.Pitch + .05f });
                        var y = Evaluate(current.Input with { Yaw = current.Input.Yaw + .05f });
                        if (p is { } dp && y is { } dy && dp.Flight.Detonated && dy.Flight.Detonated
                            && dp.Flight.Bounces == current.Flight.Bounces && dy.Flight.Bounces == current.Flight.Bounces)
                        {
                            var u = (dp.Flight.Position - current.Flight.Position) / .05f;
                            var v = (dy.Flight.Position - current.Flight.Position) / .05f;
                            var d = target - current.Flight.Position;
                            if (TryAngularStep(u, v, d, 0, out var step))
                            {
                                float pu = step.X, yv = step.Y;
                                var input = current.Input with { Pitch = MathF.Round(Math.Clamp(current.Input.Pitch + Math.Clamp(pu, -4, 4), -89, 89), 4),
                                    Yaw = MathF.Round(MathF.IEEERemainder(current.Input.Yaw + Math.Clamp(yv, -4, 4), 360), 4) };
                                if (Evaluate(input) is { } polished && Compare(polished, (current.Flight, current.Error)) < 0) current = (input, polished.Flight, polished.Error);
                            }
                        }
                    }
                    foreach (var (dp, dy) in new[] { (pitchStep, 0f), (-pitchStep, 0f), (0f, yawStep), (0f, -yawStep) })
                    {
                        if (evaluations >= limit || Enough()) break;
                        var input = before.Input with { Pitch = MathF.Round(before.Input.Pitch + dp, 4), Yaw = MathF.Round(before.Input.Yaw + dy, 4) };
                        var value = Evaluate(input);
                        if (value is { } v && Compare(v, (current.Flight, current.Error)) < 0) current = (input, v.Flight, v.Error);
                    }
                    if (originStep >= .5f)
                        foreach (var delta in new[] { Vector3.UnitX*originStep, -Vector3.UnitX*originStep, Vector3.UnitY*originStep, -Vector3.UnitY*originStep })
                        {
                            if (evaluations >= limit || Enough()) break;
                            if (!world.TryOrigin(before.Input.Feet+delta,before.Input.Crouch,out var feet)
                                || Vector3.Distance(feet,request.A.ToVector3()) > request.OriginRadius
                                || !world.CanReachOrigin(request.A.ToVector3(),feet,before.Input.Crouch)) continue;
                            var input=before.Input with { Feet=feet }; var value=Evaluate(input);
                            if (value is {} v && Compare(v, (current.Flight, current.Error)) < 0) current=(input,v.Flight,v.Error);
                        }
                    if (Compare((current.Flight, current.Error), (before.Flight, before.Error)) >= 0) { pitchStep *= .5f; yawStep *= .5f; originStep *= .5f; }
                }
                refined.Add(current.Input);
            }
        }
        RefineBeam(Math.Max(16, (request.MaxEvaluationsPerKind - evaluations) / 3));

        // Deterministic sparse escape proposals for indirect/bounce basins; hard budget.
        // These are exploration, not a certificate of unreachable space.
        int escape = 1;
        while (!Enough() && seedSets.Length > 0 && escape <= request.MaxEvaluationsPerKind)
        {
            int remaining = request.MaxEvaluationsPerKind - evaluations;
            int exploreEnd = evaluations + Math.Min(96, Math.Max(1, remaining / 2));
            while (!Enough() && evaluations < exploreEnd && escape <= request.MaxEvaluationsPerKind)
            {
                var baseSeed = seedSets[(escape - 1) % seedSets.Length][0];
                int sampleIndex = (escape - 1) / seedSets.Length + 1 + searchOffset * 997;
                Evaluate(baseSeed with { Pitch = -85 + 165 * Halton(sampleIndex, 2),
                    Yaw = baseSeed.Yaw + (Halton(sampleIndex, 3) - .5f) * 360 });
                escape++;
            }
            RefineBeam(Math.Min(256, request.MaxEvaluationsPerKind - evaluations));
        }

        // Preserve the original schedule first. Spend only simulations saved by exact
        // cross-stage matches on a damped correction of distinct bounced trajectories.
        if (request.UseTimedThrowSeeds && kind is NadeKind.He or NadeKind.Flash
            && previousCache is not null && reused >= 3 && solutions.Count == 0 && !cancel.IsCancellationRequested)
        {
            evaluationLimit = evaluations + Math.Min(reused, 48);
            var previous = previousCache.Select(p => (Input: p.Key, p.Value.Flight, p.Value.Error));
            var starts = beam.Concat(previous).Where(b => b.Flight.Bounces > 0 && float.IsFinite(b.Error))
                .GroupBy(b => (b.Input.Strength, b.Input.Crouch, b.Flight.Bounces))
                .Select(g => g.MinBy(b => b.Error)).OrderBy(b => b.Error).Take(8).ToArray();
            foreach (var start in starts)
            {
                var current = start;
                for (int i = 0; i < 3 && evaluations + 3 <= evaluationLimit && !Enough(); i++)
                {
                    const float delta = .5f;
                    float pitchDelta = current.Input.Pitch > 0 ? -delta : delta;
                    var pitch = Evaluate(current.Input with { Pitch = current.Input.Pitch + pitchDelta });
                    if (Enough()) break;
                    var yaw = Evaluate(current.Input with { Yaw = current.Input.Yaw + delta });
                    if (pitch is not { } p || yaw is not { } y || Enough() || !p.Flight.Detonated || !y.Flight.Detonated
                        || p.Flight.Bounces != current.Flight.Bounces || y.Flight.Bounces != current.Flight.Bounces) break;
                    var u = (p.Flight.Position - current.Flight.Position) / pitchDelta;
                    var v = (y.Flight.Position - current.Flight.Position) / delta;
                    float damping = .0025f * (u.LengthSquared() + v.LengthSquared()) + .0001f;
                    if (!TryAngularStep(u, v, target - current.Flight.Position, damping, out var step)) break;
                    step *= Math.Min(1, 12 / MathF.Max(.001f, step.Length()));
                    var next = current.Input with { Pitch = Math.Clamp(current.Input.Pitch + step.X, -89, 89), Yaw = current.Input.Yaw + step.Y };
                    if (Evaluate(next) is not { } candidate || candidate.Error >= current.Error) break;
                    current = (next, candidate.Flight, candidate.Error);
                }
                if (Enough() || evaluations + 3 > evaluationLimit) break;
            }
        }
        evaluations -= reused;
        string status = cancel.IsCancellationRequested ? "cancelled" : solutions.Count > 0 ? "candidate_found" : origins.Count == 0 ? "no_valid_origin" : "no_candidate_within_budget";
        progress?.Invoke(evaluations, nearest, solutions.ToArray());
        var best = beam.Count == 0 ? default : beam.MinBy(b => b.Error);
        AttemptSummary? nearestAttempt = beam.Count == 0 ? null : new(Float3.From(best.Input.Feet),
            best.Input.Pitch, best.Input.Yaw, best.Input.Strength, best.Input.Crouch, Float3.From(best.Flight.Position))
            { Motion = best.Input.Motion, RunTicks = best.Input.RunTicks, MoveDirection = best.Input.MoveDirection };
        return new(kind, status, evaluations, cacheHits, physics.Sweeps - initialSweeps,
            timer.Elapsed.TotalMilliseconds, nearest, nearestAttempt, solutions.ToArray());
    }

    private IEnumerable<ThrowInput> BounceSeeds(List<(Vector3 Feet, bool Crouch)> origins, Vector3 target, NadeKind kind, float[] strengths)
    {
        if (origins.Count == 0) yield break;
        foreach (var origin in origins.OrderBy(o => Vector3.DistanceSquared(o.Feet, origins[0].Feet)))
        {
            var eye = origin.Feet + Vector3.UnitZ * world.EyeHeight(origin.Feet, origin.Crouch);
            List<(Vector3 Normal, float Distance)> planes = [];
            // Eight local BVH probes find nearby walls; reflect the target to propose a
            // one-bounce azimuth. Restitution/gravity are resolved by forward simulation.
            for (int i = 0; i < 8; i++)
            {
                float angle = i * MathF.Tau / 8;
                var hit = physics.Probe(eye, eye + new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0) * 768);
                if (!hit.Hit || hit.StartSolid || MathF.Abs(hit.Normal.Z) > .2f) continue;
                var planePoint = hit.End - hit.Normal * 2;
                float distance = Vector3.Dot(planePoint, hit.Normal);
                if (planes.Any(p => Vector3.Dot(p.Normal, hit.Normal) > .99f && MathF.Abs(p.Distance - distance) < 4)) continue;
                if (Vector3.Dot(target - planePoint, hit.Normal) <= 0) continue;
                planes.Add((hit.Normal, distance));
            }
            foreach (var plane in planes)
            {
                var reflected = target - 2 * (Vector3.Dot(target, plane.Normal) - plane.Distance) * plane.Normal;
                float yaw = MathF.Atan2(reflected.Y - eye.Y, reflected.X - eye.X) * 180 / MathF.PI;
                foreach (float strength in strengths)
                {
                    yield return new(origin.Feet, -10, yaw, strength, origin.Crouch);
                    yield return Seeds(origin.Feet, origin.Crouch, strength, reflected, kind).First();
                }
            }
        }
    }

    private IEnumerable<ThrowInput> Seeds(Vector3 feet, bool crouch, float strength, Vector3 target, NadeKind kind, string motion = "still", int runTicks = 0, string moveDirection = "forward")
    {
        float speed = physics.Speed(strength), gravity = physics.Settings.Gravity * physics.Settings.GravityScale;
        var source = feet + Vector3.UnitZ * (world.EyeHeight(feet, crouch) + 12 * strength - 12);
        var d = target - source;
        float range = MathF.Max(new Vector2(d.X, d.Y).Length(), .01f);
        float yaw = MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
        List<float> pitches = [];
        float s2 = speed * speed;
        float discriminant = s2 * s2 - gravity * (gravity * range * range + 2 * d.Z * s2);
        // Negative discriminant rejects only a direct ballistic SEED, not bounce solutions.
        if (discriminant >= 0)
        {
            float root = MathF.Sqrt(discriminant);
            pitches.Add(GrenadePhysics.ViewPitch(-MathF.Atan2(s2 - root, gravity * range) * 180 / MathF.PI));
        }
        // Low-angle bounce exploration must be tried before a high arc consumes the
        // entire seed share. The endpoint rollout, not this proposal, decides success.
        pitches.Add(-10);
        if (kind is NadeKind.He or NadeKind.Flash)
        {
            const float time = GrenadePhysics.TimedFuseSeconds;
            float vertical = (d.Z + .5f * gravity * time * time) / time;
            pitches.Add(GrenadePhysics.ViewPitch(-MathF.Atan2(vertical, range / time) * 180 / MathF.PI));
        }
        if (discriminant >= 0)
            pitches.Add(GrenadePhysics.ViewPitch(-MathF.Atan2(s2 + MathF.Sqrt(discriminant), gravity * range) * 180 / MathF.PI));
        pitches.AddRange([-35, -65, 20]);
        foreach (float pitch in pitches.Distinct()) yield return new(feet, Math.Clamp(pitch, -89, 89), yaw, strength, crouch) { Motion = motion, RunTicks = runTicks, MoveDirection = moveDirection };
    }

    private static bool TryAngularStep(Vector3 pitch, Vector3 yaw, Vector3 residual, float damping, out Vector2 step)
    {
        float pp = Vector3.Dot(pitch, pitch) + damping, yy = Vector3.Dot(yaw, yaw) + damping;
        float py = Vector3.Dot(pitch, yaw), det = pp * yy - py * py;
        step = default;
        if (!(det > .001f)) return false;
        float rp = Vector3.Dot(residual, pitch), ry = Vector3.Dot(residual, yaw);
        step = new((rp * yy - ry * py) / det, (ry * pp - rp * py) / det);
        return true;
    }

    private static float Halton(int index, int radix)
    {
        float value = 0, fraction = 1;
        while (index > 0) { fraction /= radix; value += fraction * (index % radix); index /= radix; }
        return value;
    }
}
