using System.Net;
using System.Text.RegularExpressions;

namespace Cs2Grenades;

public sealed partial class BotService
{
    static readonly Regex VisualFile = new(
        @"\A(?:scene\.json|geometry\.bin|t[0-9]+\.(?:webp|png)|m[0-9]+\.webp|w[0-9]+_g_t[A-Za-z]+_-?[0-5]\.webp)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    async Task<bool> ServeMapAsset(HttpListenerContext context)
    {
        var req = context.Request;
        var path = req.Url!.AbsolutePath;
        if (!path.StartsWith("/visual/", StringComparison.Ordinal)) return false;
        var res = context.Response;
        var parts = path.Split('/');
        if (req.HttpMethod != "GET" || parts.Length != 4 ||
            !BotSolveRequest.SupportedMaps.Contains(parts[2]) ||
            (parts[3] != "ready" && !VisualFile.IsMatch(parts[3])))
        {
            res.StatusCode = 404;
            return true;
        }

        var map = parts[2];
        var name = parts[3];
        var build = VisualExport.Load(gameRoot, map);
        if (name == "ready")
        {
            // Poll while the initial VPK export runs without holding the simulation lock.
            res.Headers["Cache-Control"] = "no-store";
            if (!build.IsCompleted) { res.StatusCode = 202; return true; }
            await build;
            res.StatusCode = 204;
            return true;
        }
        var directory = await build;
        bool gzip = name == "geometry.bin";
        string file = Path.Combine(directory, gzip ? name + ".gz" : name);
        if (!File.Exists(file)) { res.StatusCode = 404; return true; }
        var info = new FileInfo(file);
        var etag = $"\"{info.LastWriteTimeUtc.Ticks:x}-{info.Length:x}\"";
        res.Headers["Cache-Control"] = "private, no-cache";
        res.Headers["ETag"] = etag;
        if (req.Headers["If-None-Match"] == etag) { res.StatusCode = 304; return true; }
        res.ContentType = Path.GetExtension(name) switch
        {
            ".json" => "application/json",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
        if (gzip) res.Headers["Content-Encoding"] = "gzip";
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        res.ContentLength64 = stream.Length;
        try { await stream.CopyToAsync(res.OutputStream); }
        catch (Exception e) when (e is IOException or HttpListenerException or ObjectDisposedException)
        {
            // Switching maps cancels pending texture downloads.
            res.Abort();
        }
        return true;
    }
}
