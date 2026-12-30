using System.Numerics;
using System.Text.Json;
using System.Net;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed partial class BotService
{
    string viewerMap = "";
    byte[]? mapPreview;
    sealed record Query(float[] A, float[] B, string Kind);

    async Task<bool> ServeViewer(HttpListenerContext context)
    {
        var req = context.Request;
        var res = context.Response;
        string path = req.Url!.AbsolutePath;
        if (req.HttpMethod == "GET" && path is "/" or "/index.html" or "/app.js" or "/style.css" or "/licenses.txt")
        {
            string file = path == "/" ? "index.html" : path[1..];
            res.ContentType = file switch { "licenses.txt" => "text/plain; charset=utf-8", "app.js" => "text/javascript", "style.css" => "text/css", _ => "text/html; charset=utf-8" };
            res.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'";
            using var data = typeof(BotService).Assembly.GetManifestResourceStream("viewer/" + file)
                ?? throw new InvalidOperationException($"Missing viewer asset: {file}");
            res.ContentLength64 = data.Length;
            await data.CopyToAsync(res.OutputStream);
            return true;
        }
        if ((req.HttpMethod, path) is not (("GET", "/api/map") or ("POST", "/api/solve"))) return false;
        var map = req.QueryString["map"] ?? viewerMap;
        if (!BotSolveRequest.SupportedMaps.Contains(map) || !File.Exists(Path.Combine(gameRoot, "maps", map + ".vpk")))
            throw new ArgumentException("Map unavailable. Return to the home page to select another map.");
        Query? input = null;
        if (path == "/api/solve")
        {
            if (req.ContentLength64 is < 1 or > 8192) throw new ArgumentException("Invalid request size");
            input = await JsonSerializer.DeserializeAsync<Query>(req.InputStream, json) ?? throw new ArgumentException("Missing query");
            if (input.A is not { Length: 3 } || input.B is not { Length: 3 }) throw new ArgumentException("Expected XYZ coordinates");
        }
        res.ContentType = "application/json";
        if (!await gate.WaitAsync(0))
        {
            res.StatusCode = 409;
            await Send("{\"error\":\"Solver busy. Retry shortly.\"}"u8.ToArray());
            return true;
        }
        byte[] body;
        try
        {
            body = await Task.Run(() => {
                LoadMap(map);
                if (input == null) return mapPreview ??= Preview(arena!);
                var origin = Point(input.A);
                if (arena!.TryGround(origin.ToVector3(), out var grounded))
                    origin = Float3.From(grounded);
                var query = new BotSolveRequest(map, input.Kind, origin, Point(input.B), 4096, 0).Query()
                    with { EndpointOnly = false, MaxSolutionsPerKind = 6 };
                var result = new InverseSolver(world!, settings).Solve(query)[0];
                return JsonSerializer.SerializeToUtf8Bytes(new {
                    liveValidated = false, result.Status, result.Evaluations,
                    solutions = result.Solutions.Select(s => new {
                        s.Pitch, s.Yaw, s.Error, s.Feet, s.Strength, s.Crouch, s.Seconds, s.Bounces,
                        label = $"{(s.Crouch ? "Crouch" : "Stand")} · {s.Strength:P0} · {s.Seconds:F2}s",
                        path = s.Path.Select(p => new[] { p.X, p.Y, p.Z })
                    })
                }, compact);
            });
        }
        finally { gate.Release(); }
        await Send(body);
        return true;

        static Float3 Point(float[] a) => new(a[0], a[1], a[2]);
        async Task Send(byte[] bytes)
        {
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
        }
    }

    // Project upright collision faces near playable height. The solver uses the original 3D scene.
    byte[] Preview(Source2MapArena scene)
    {
        var spawn = scene.Summary.SpawnPoints.First(s => s.Enabled).FeetPosition;
        var lines = new HashSet<(int X, int Y, int U, int V)>();
        foreach (var (a,b,c) in scene.MapTriangles())
        {
            if (Math.Min(a.Z, Math.Min(b.Z,c.Z)) > spawn.Z + 240 || Math.Max(a.Z, Math.Max(b.Z,c.Z)) < spawn.Z - 240) continue;
            var n = Vector3.Cross(b-a,c-a);
            if (Math.Abs(n.Z) > .25f * n.Length() || n.LengthSquared() < 10000) continue;
            Add(a,b); Add(b,c); Add(c,a);
        }
        if (lines.Count == 0) throw new InvalidOperationException("Empty collision preview");
        return JsonSerializer.SerializeToUtf8Bytes(new {
            maps = BotSolveRequest.SupportedMaps.Where(m => File.Exists(Path.Combine(gameRoot, "maps", m + ".vpk"))),
            map = scene.Summary.Map, spawn = new[] { spawn.X, spawn.Y, spawn.Z },
            lines = lines.Select(l => new[] { l.X,l.Y,l.U,l.V }),
            bounds = new[] { lines.Min(l=>l.X), lines.Min(l=>Math.Min(l.Y,l.V)), lines.Max(l=>l.U), lines.Max(l=>Math.Max(l.Y,l.V)) }
        }, compact);

        void Add(Vector3 a, Vector3 b)
        {
            if (a.X > b.X || (a.X == b.X && a.Y > b.Y)) (a,b) = (b,a);
            if (Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y) < 12 || Math.Abs(a.X-spawn.X)>7000 || Math.Abs(a.Y-spawn.Y)>7000
                || Math.Abs(b.X-spawn.X)>7000 || Math.Abs(b.Y-spawn.Y)>7000) return;
            lines.Add(((int)a.X,(int)a.Y,(int)b.X,(int)b.Y));
        }
    }
}
