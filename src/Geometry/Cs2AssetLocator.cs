namespace Cs2Grenades.Geometry;

public static class Cs2AssetLocator
{
    private static readonly string[] CommonRoots =
    [
        @"C:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\csgo",
        @"C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo",
    ];

    static IEnumerable<string> SteamRoots()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        var steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrWhiteSpace(steam)) yield break;
        const string game = @"steamapps\common\Counter-Strike Global Offensive\game\csgo";
        yield return Path.Combine(steam, game);
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        string[] lines;
        try { lines = File.ReadAllLines(vdf); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var line in lines)
        {
            var fields = line.Split('"');
            if (fields.Length >= 5 && fields[1] == "path")
                yield return Path.Combine(fields[3].Replace(@"\\", @"\"), game);
        }
    }

    public static string ResolveGameRoot(string? requestedRoot)
    {
        var candidates = new List<string?>
        {
            requestedRoot,
            System.Environment.GetEnvironmentVariable("CS2_GAME_ROOT"),
        };
        candidates.AddRange(CommonRoots);

        foreach (var candidate in candidates.Concat(SteamRoots()))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var fullPath = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(fullPath, "pak01_dir.vpk")))
            {
                return fullPath;
            }
        }

        throw new DirectoryNotFoundException(
            "Could not find a CS2 game/csgo directory containing pak01_dir.vpk. " +
            "Pass --cs2-root or set CS2_GAME_ROOT.");
    }

    public static (string BaseVpk, string MapVpk) ResolveVpks(string gameRoot, string mapName)
    {
        var baseVpk = Path.Combine(gameRoot, "pak01_dir.vpk");
        var mapVpk = Path.Combine(gameRoot, "maps", $"{mapName}.vpk");

        if (!File.Exists(baseVpk))
        {
            throw new FileNotFoundException("CS2 base package was not found.", baseVpk);
        }

        if (!File.Exists(mapVpk))
        {
            throw new FileNotFoundException($"CS2 map package '{mapName}' was not found.", mapVpk);
        }

        return (baseVpk, mapVpk);
    }
}
