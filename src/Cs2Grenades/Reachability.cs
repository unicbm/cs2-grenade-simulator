using System.Numerics;
using System.Text.Json;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed partial class BotService
{
    byte[] Reach(Float3 origin, string kind)
    {
        var query = new BotSolveRequest(arena!.Summary.Map, kind, origin, origin, 2048, 0).Query();
        var result = Reachability.Sample(world!, settings, query);
        return JsonSerializer.SerializeToUtf8Bytes(new {
            liveValidated = false, result.Status, result.Evaluations,
            solutions = result.Solutions.Select(s => Playback(query.Kinds[0], s))
        }, compact);
    }
}

internal static class Reachability
{
    // Keep one actual throw per voxel. A cell centre or averaged endpoint could be inside a wall.
    internal static (string Status, int Evaluations, Solution[] Solutions) Sample(
        IThrowWorld world, PhysicsSettings settings, SolveRequest query)
    {
        var kind = query.Kinds.Single();
        var origin = query.A.ToVector3();
        var templates = new List<ThrowInput>();
        foreach (bool crouch in query.Stances)
        {
            if (!world.TryOrigin(origin, crouch, out var feet) || Vector3.Distance(feet, origin) > .05f) continue;
            foreach (float strength in query.Strengths)
                templates.Add(new(feet, 0, 0, strength, crouch));
        }
        if (templates.Count == 0) return ("no_valid_origin", 0, []);

        var physics = new GrenadePhysics(world, settings);
        var cells = new Dictionary<(int, int, int), Solution>();
        for (int i = 0; i < query.MaxEvaluationsPerKind; i++)
        {
            // The R2 sequence covers both angle axes even for short searches. Rotate the
            // stance/strength templates independently of the orientation of the map.
            var input = templates[i % templates.Count] with {
                Pitch = MathF.Round((float)(-86 + 125 * ((.5 + i * .7548776662466927) % 1)), 4),
                Yaw = MathF.Round((float)(-180 + 360 * ((.5 + i * .5698402909980532) % 1)), 4)
            };
            var flight = physics.Simulate(kind, input);
            if (!flight.Detonated || query.RequireMolotovContact && flight.EndReason != "slope_contact_proxy") continue;
            var p = flight.Position;
            if (Vector2.DistanceSquared(new(p.X, p.Y), new(origin.X, origin.Y)) < 192 * 192) continue;
            var key = ((int)MathF.Floor(p.X / 96), (int)MathF.Floor(p.Y / 96), (int)MathF.Floor(p.Z / 64));
            if (cells.TryGetValue(key, out var prior) && prior.Seconds <= flight.Seconds) continue;
            cells[key] = new(Float3.From(input.Feet), input.Pitch, input.Yaw, input.Strength, input.Crouch,
                Float3.From(flight.ReleasePosition), Float3.From(flight.ReleaseVelocity), Float3.From(p), 0,
                flight.Seconds, flight.Bounces, flight.EndReason, []);
        }

        // Discovery order prioritizes broad coverage over late samples in dense clusters.
        // Bound the response before generating detailed playback paths.
        return (cells.Count == 0 ? "no_candidate_within_budget" : "candidate_found",
            query.MaxEvaluationsPerKind, cells.Values.Take(192).ToArray());
    }
}
