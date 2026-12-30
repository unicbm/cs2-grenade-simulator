using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Cs2Grenades.Geometry;

namespace Cs2Grenades;

public sealed record BotSolveRequest(string Map, string Kind, Float3 A, Float3 B, int Budget, float OriginRadius = 32, float TargetRadius = 64)
{
    internal static readonly string[] SupportedMaps = ["de_dust2", "de_inferno", "de_anubis", "de_cache", "de_ancient", "de_mirage", "de_nuke"];

    public SolveRequest Query()
    {
        if (!SupportedMaps.Contains(Map) || Kind is not ("he" or "smoke" or "molotov" or "flash") || Budget is < 1 or > 4096
            || !float.IsFinite(OriginRadius) || OriginRadius is < 0 or > 48 || !float.IsFinite(TargetRadius) || TargetRadius is <= 0 or > 96)
            throw new ArgumentException("Bot service supports HE/smoke/molotov/flash on supported maps, budget <=4096, origin <=48, target <=96");
        var query = new SolveRequest { A = A, B = B, OriginRadius = OriginRadius, TargetRadius = TargetRadius,
            Kinds = [Kind switch { "he" => NadeKind.He, "flash" => NadeKind.Flash, "molotov" => NadeKind.Molotov, _ => NadeKind.Smoke }],
            RequireMolotovContact = Kind == "molotov",
            EndpointOnly = true,
            UseTimedThrowSeeds = Kind is "he" or "flash",
            TargetMode = Kind switch { "smoke" => "smoke", "molotov" => "fire", _ => "landing" },
            Strengths = [1, .5f, 0], Stances = [false, true], Motions = ["still"],
            MaxEvaluationsPerKind = Budget, MaxSolutionsPerKind = 1, PreferLandmarks = false };
        query.Validate(); return query;
    }
}

// The workbench and the standalone host use the same bounded solver implementation.
// Its arena is separate: CS2 map changes must not dispose the browser's active arena.
public sealed partial class BotService(string gameRoot, PhysicsSettings settings, JsonSerializerOptions json) : IDisposable
{
    readonly SemaphoreSlim gate = new(1);
    readonly JsonSerializerOptions compact = new(json) { WriteIndented = false };
    Source2MapArena? arena;
    ArenaThrowWorld? world;

    void LoadMap(string map)
    {
        if (arena?.Summary.Map == map) return;
        var next = new Source2MapArena(gameRoot, map, collisionProbeCount: 0);
        try
        {
            var nextWorld = new ArenaThrowWorld(next);
            var a = next.Summary.SpawnPoints.First(s => s.Enabled).FeetPosition.ToVector3();
            if (nextWorld.TryOrigin(a, false, out var feet))
                _ = new GrenadePhysics(nextWorld, settings).Simulate(NadeKind.Smoke, new(feet, -25, 0, 1, false));
            sessions.Clear();
            arena?.Dispose(); arena = next; world = nextWorld;
        }
        catch { next.Dispose(); throw; }
    }

    public static async Task Run(string gameRoot, string initialMap, PhysicsSettings settings, int port, JsonSerializerOptions json, bool desktop = false)
    {
        if (port is < 1024 or > 65535 || !BotSolveRequest.SupportedMaps.Contains(initialMap)) throw new ArgumentException("Invalid bot service map/port");
        using var service = new BotService(gameRoot, settings, json);
        service.viewerMap = initialMap;
        service.LoadMap(initialMap);
        using var listener = new HttpListener();
        string url = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(url);
        listener.Start();
        Console.WriteLine($"CS2 Grenade Simulator: {url} ({initialMap})");
        if (desktop)
        {
            Console.WriteLine("Keep this window open while using the planner. Close it to stop.");
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { Console.WriteLine($"Open {url} in your browser."); }
        }
        while (listener.IsListening) _ = Handle(await listener.GetContextAsync());

        async Task Handle(HttpListenerContext context)
        {
            try { await service.Handle(context); }
            catch (Exception e) when (e is HttpListenerException or IOException) { Console.Error.WriteLine(e.Message); }
            finally { context.Response.Close(); }
        }
    }

    public async Task Handle(HttpListenerContext context, string host = "bot-service")
    {
        bool held = false;
        try
        {
            var req = context.Request;
            context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            if (req.Headers["Sec-Fetch-Site"] == "cross-site" && req.Headers["Sec-Fetch-Mode"] != "navigate")
            {
                context.Response.StatusCode = 403;
                return;
            }
            if (await ServeMapAsset(context) || await ServeViewer(context)) return;
            object answer;
            if (context.Request.HttpMethod == "GET" && context.Request.Url!.AbsolutePath == "/health")
                answer = new { ready = true, schema = "nade-bot.v1", host, map = arena?.Summary.Map, busy = gate.CurrentCount == 0,
                    processId = Environment.ProcessId, solverBuild = typeof(InverseSolver).Module.ModuleVersionId.ToString("N") };
            else if (context.Request.HttpMethod == "POST" && context.Request.Url!.AbsolutePath == "/solve")
            {
                if (context.Request.ContentLength64 is < 0 or > 8192) throw new ArgumentException("Request too large");
                var request = await JsonSerializer.DeserializeAsync<BotSolveRequest>(context.Request.InputStream, json)
                    ?? throw new ArgumentException("Null bot request");
                var query = request.Query();
                if (!await gate.WaitAsync(0)) { context.Response.StatusCode = 429; answer = new { error = "solver_busy" }; }
                else
                {
                    held = true;
                    answer = await Task.Run(() => {
                        LoadMap(request.Map);
                        var timer = Stopwatch.StartNew();
                        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                        var solver = new InverseSolver(world!, settings);
                        var result = solver.Solve(query, deadline.Token)[0];
                        var solution = result.Solutions.FirstOrDefault();
                        return new { status = solution == null ? (deadline.IsCancellationRequested ? "deadline" : result.Status) : "candidate_found",
                            request.Map, request.Kind, feet = solution?.Feet, releasePosition = solution?.ReleasePosition,
                            releaseVelocity = solution?.ReleaseVelocity, detonationPosition = solution?.DetonationPosition,
                            flightTicks = solution?.FlightTicks ?? 0, result.Evaluations, simulations = solver.Simulations,
                            milliseconds = timer.Elapsed.TotalMilliseconds, liveValidated = false };
                    });
                }
            }
            else { context.Response.StatusCode = 404; answer = new { error = "unknown_endpoint" }; }
            await Send(answer);
        }
        catch (Exception e)
        {
            context.Response.StatusCode = e is ArgumentException or JsonException ? 400 : 500;
            Console.Error.WriteLine($"[Cs2Grenades/bot] {e.Message}");
            await Send(new { error = e.Message });
        }
        finally { if (held) gate.Release(); }

        async Task Send(object value)
        {
            context.Response.ContentType = "application/json";
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, compact);
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
        }
    }

    public void Dispose() { arena?.Dispose(); gate.Dispose(); }
}
