using System.Numerics;
using System.Text.Json;
using System.Net;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed partial class BotService
{
    string viewerMap = "";
    sealed record Query(float[]? A, float[]? B, string Kind, string Mode = "pair");

    async Task<bool> ServeViewer(HttpListenerContext context)
    {
        var req = context.Request;
        var res = context.Response;
        string path = req.Url!.AbsolutePath;
        const string prefix = "/viewmodel/";
        if (req.HttpMethod == "GET" && path.StartsWith(prefix, StringComparison.Ordinal))
        {
            var name = path[prefix.Length..];
            var resources = await HandModel.Load(gameRoot);
            if (!resources.TryGetValue(name, out var bytes)) { res.StatusCode = 404; return true; }
            res.Headers["Cache-Control"] = "no-store";
            res.ContentType = Path.GetExtension(name) switch
            {
                ".json" => "application/json",
                ".webp" => "image/webp",
                ".png" => "image/png",
                _ => "application/octet-stream"
            };
            await Send(bytes);
            return true;
        }
        bool script = path.EndsWith(".js", StringComparison.Ordinal) &&
            typeof(BotService).Assembly.GetManifestResourceInfo("viewer" + path) != null;
        if (req.HttpMethod == "GET" && (script || path is "/" or "/index.html" or "/style.css" or "/licenses.txt"))
        {
            string file = path == "/" ? "index.html" : path[1..];
            res.ContentType = script ? "text/javascript" : file switch { "licenses.txt" => "text/plain; charset=utf-8", "style.css" => "text/css", _ => "text/html; charset=utf-8" };
            res.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'";
            using var data = typeof(BotService).Assembly.GetManifestResourceStream("viewer/" + file)
                ?? throw new InvalidOperationException($"Missing viewer asset: {file}");
            res.ContentLength64 = data.Length;
            await data.CopyToAsync(res.OutputStream);
            return true;
        }
        if ((req.HttpMethod, path) is not (("GET", "/api/map") or ("POST", "/api/solve" or "/api/pick" or "/api/practice"))) return false;
        var map = req.QueryString["map"] ?? viewerMap;
        if (!BotSolveRequest.SupportedMaps.Contains(map) || !File.Exists(Path.Combine(gameRoot, "maps", map + ".vpk")))
            throw new ArgumentException("Map unavailable. Return to the home page to select another map.");
        PracticeInput? practice = null;
        Query? input = null;
        PickQuery? pick = null;
        if (req.HttpMethod == "POST" && req.ContentLength64 is < 1 or > 8192)
            throw new ArgumentException("Invalid request size");
        if (path == "/api/practice")
            practice = await JsonSerializer.DeserializeAsync<PracticeInput>(req.InputStream, json) ?? throw new ArgumentException("Missing practice input.");
        else if (path == "/api/pick")
            pick = await JsonSerializer.DeserializeAsync<PickQuery>(req.InputStream, json) ?? throw new ArgumentException("Missing camera ray");
        else if (path == "/api/solve")
        {
            input = await JsonSerializer.DeserializeAsync<Query>(req.InputStream, json) ?? throw new ArgumentException("Missing query");
            if (input.Mode is not ("pair" or "reach" or "reverse")) throw new ArgumentException("Unknown search mode");
            if ((input.Mode != "reverse" && !Valid(input.A)) || (input.Mode != "reach" && !Valid(input.B))) throw new ArgumentException("Expected XYZ coordinates");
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
                if (practice != null) return Practice(practice);
                if (pick != null) return Pick(arena!, pick);
                if (input == null) return MapInfo(arena!);
                var reverse = input.Mode == "reverse";
                var origin = Point(reverse ? input.B! : input.A!);
                if (!reverse && arena!.TryGround(origin.ToVector3(), out var grounded))
                    origin = Float3.From(grounded);
                if (input.Mode == "reach") return Reach(origin, input.Kind);
                var query = new BotSolveRequest(map, input.Kind, origin, Point(input.B!), 4096, 0).Query()
                    with { EndpointOnly = false, MaxSolutionsPerKind = 6 };
                var result = reverse ? ReverseSearch.Solve(arena!, world!, settings, query) : new InverseSolver(world!, settings).Solve(query)[0];
                return JsonSerializer.SerializeToUtf8Bytes(new {
                    liveValidated = false, result.Status, result.Evaluations,
                    solutions = result.Solutions.Select(s => Playback(result.Kind, s))
                }, compact);
            });
        }
        finally { gate.Release(); }
        await Send(body);
        return true;

        static bool Valid(float[]? v) => v is { Length: 3 } && v.All(x => Math.Abs(x) <= 65536);
        static Float3 Point(float[] a) => new(a[0], a[1], a[2]);
        async Task Send(byte[] bytes)
        {
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
        }
    }

    byte[] MapInfo(Source2MapArena scene)
    {
        var start = scene.Summary.SpawnPoints.First(s => s.Enabled);
        var spawn = start.FeetPosition;
        if (scene.TryPawnGround(spawn.ToVector3(), false, out var floor))
            spawn = Float3.From(floor);
        return JsonSerializer.SerializeToUtf8Bytes(new {
            maps = BotSolveRequest.SupportedMaps.Where(m => File.Exists(Path.Combine(gameRoot, "maps", m + ".vpk"))),
            map = scene.Summary.Map, spawnYaw = start.ViewAnglesDegrees.Y, spawn = new[] { spawn.X, spawn.Y, spawn.Z }
        }, compact);
    }
}
