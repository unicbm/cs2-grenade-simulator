using System.Diagnostics;
using System.Numerics;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

internal static class ReverseSearch
{
    public static KindResult Solve(Source2MapArena arena, IThrowWorld world, PhysicsSettings settings, SolveRequest query) =>
        Solve(arena.ReverseOrigins(), world, settings, query);

    private readonly record struct Candidate(Float3 Feet, AttemptSummary? Seed);

    internal static KindResult Solve(IReadOnlyList<Vector3> positions, IThrowWorld world, PhysicsSettings settings, SolveRequest query)
    {
        query.Validate();
        var timer = Stopwatch.StartNew();
        var kind = query.Kinds.Single();
        var target = query.B.ToVector3();
        int limit = Math.Clamp(query.MaxEvaluationsPerKind / 128, 1, 128);
        var active = new List<Candidate>();
        // Interleave near and distant areas so one dense corridor cannot consume the budget.
        var bands = positions.Where(p => Vector3.DistanceSquared(p, target) >= 192 * 192)
            .GroupBy(p => (int)(Vector3.Distance(p, target) / 480))
            .OrderBy(g => g.Key).Take(6)
            .Select(g => new Queue<Vector3>(g.OrderBy(p => Vector3.DistanceSquared(p, target)))).ToList();
        while (active.Count < limit && bands.Count > 0)
        {
            foreach (var band in bands)
            {
                while (band.TryDequeue(out var p))
                {
                    if (active.Any(c => Vector3.DistanceSquared(c.Feet.ToVector3(), p) < 128 * 128)) continue;
                    if (!world.TryOrigin(p, true, out var feet) || Math.Abs(feet.Z - p.Z) > 20) continue;
                    active.Add(new(Float3.From(feet), null));
                    break;
                }
                if (active.Count >= limit) break;
            }
            bands.RemoveAll(b => b.Count == 0);
        }

        bool valid = active.Count > 0;
        var found = new List<Solution>();
        int used = 0, hits = 0, allowance = 64;
        long sweeps = 0;
        float? nearest = null;
        AttemptSummary? attempt = null;
        // Race independent forward searches with one shared budget and an unchanged B.
        while (active.Count > 0 && used < query.MaxEvaluationsPerKind)
        {
            int budget = Math.Min(allowance, (query.MaxEvaluationsPerKind - used) / active.Count);
            if (budget == 0) break;
            var misses = new List<KindResult>();
            foreach (var candidate in active)
            {
                var forward = query with { SearchMode = "forward", A = candidate.Feet, OriginRadius = 0,
                    MaxEvaluationsPerKind = budget, MaxSolutionsPerKind = 1, FallbackTargetRadius = null };
                ThrowInput[]? proposals = candidate.Seed is { } seed
                    ? [new(seed.Feet.ToVector3(), seed.Pitch, seed.Yaw, seed.Strength, seed.Crouch)
                        { Motion = seed.Motion, RunTicks = seed.RunTicks, MoveDirection = seed.MoveDirection }]
                    : null;
                var result = new InverseSolver(world, settings).Solve(forward, searchOffset: used, proposals: proposals)[0];
                used += result.Evaluations;
                hits += result.CacheHits;
                sweeps += result.Sweeps;
                if (result.NearestMiss is { } miss && (nearest is null || miss < nearest))
                {
                    nearest = miss;
                    attempt = result.NearestAttempt;
                }
                if (result.Solutions.FirstOrDefault() is { } solution) found.Add(solution);
                else if (result.NearestAttempt != null) misses.Add(result);
            }
            if (found.Count >= query.MaxSolutionsPerKind) break;
            active = misses.OrderBy(r => r.NearestMiss ?? float.PositiveInfinity)
                .Take((active.Count + 1) / 2).Select(r => new Candidate(r.NearestAttempt!.Feet, r.NearestAttempt)).ToList();
            allowance = Math.Min(allowance * 4, 16384);
        }
        found.Sort(query.CompareSolutions);
        string status = found.Count > 0 ? "candidate_found" : valid ? "no_candidate_within_budget" : "no_valid_origin";
        return new(kind, status, used, hits, sweeps, timer.Elapsed.TotalMilliseconds, nearest, attempt,
            found.Take(query.MaxSolutionsPerKind).ToArray());
    }
}
