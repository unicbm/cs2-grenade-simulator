using System.Text.Json;
using System.Text.Json.Serialization;
using Cs2Grenades.Geometry;
using Cs2Grenades;

bool desktop = args.Length == 0;
try
{
    var options = new Dictionary<string, string>();
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--desktop") { desktop = true; continue; }
        if (args[i] is "--help" or "-h")
        {
            Console.WriteLine("Cs2Grenades [--desktop] [--map de_dust2] [--port 8718] [--cs2-root path] [--physics settings.json]");
            return 0;
        }
        if (args[i] is not ("--map" or "--port" or "--cs2-root" or "--physics") || i + 1 == args.Length)
            throw new ArgumentException($"Unknown or incomplete option: {args[i]}");
        options.Add(args[i], args[++i]);
    }

    var json = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    var settings = options.TryGetValue("--physics", out var path)
        ? JsonSerializer.Deserialize<PhysicsSettings>(File.ReadAllText(path), json) ?? throw new InvalidDataException("Null settings")
        : new PhysicsSettings();
    settings.Validate();
    string root;
    try { root = Cs2AssetLocator.ResolveGameRoot(options.GetValueOrDefault("--cs2-root")); }
    catch (DirectoryNotFoundException) when (desktop)
    {
        Console.Write("CS2 not detected. Paste the path to game/csgo: ");
        root = Cs2AssetLocator.ResolveGameRoot(Console.ReadLine()?.Trim().Trim('"'));
    }
    Console.WriteLine($"Loading CS2 map files from {root} ...");
    await BotService.Run(root,
        options.GetValueOrDefault("--map", "de_dust2"), settings, int.Parse(options.GetValueOrDefault("--port", "8718")), json, desktop);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"Cs2Grenades: {e.Message}");
    if (desktop && !Console.IsInputRedirected)
    {
        Console.WriteLine("Press Enter to exit.");
        Console.ReadLine();
    }
    return 1;
}
