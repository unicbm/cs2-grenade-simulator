# Solver and API

The viewer searches standing and crouched throws at three strengths. It keeps up to six candidates within a budget of 4096 evaluations. It aims for a 64-unit tolerance using the selected grenade's target metric. A smoke coverage score and a fire contact score can differ from straight-line landing distance. Failure to find a candidate does not establish impossibility.

```powershell
$url = 'http://127.0.0.1:8718'
$a = (Invoke-RestMethod "$url/api/map").spawn
$b = @(($a[0]+160), $a[1], $a[2])
$body = @{a=$a; b=$b; kind='smoke'} | ConvertTo-Json -Compress
(Invoke-RestMethod "$url/api/solve" -Method Post -Body $body -ContentType application/json).solutions
```

Coordinates are XYZ game units. Pitch and yaw are degrees, time is in seconds. Other kinds are `molotov`, `he` and `flash`. See [Viewer.cs](src/Cs2Grenades/Viewer.cs) for the response, [BotService.cs](src/Cs2Grenades/BotService.cs) for the separate single-candidate /solve contract and supported maps, and [InverseSolver.cs](src/Cs2Grenades/InverseSolver.cs) for proposal generation, caching and refinement.

For forward simulation, reference the Cs2Grenades project from .NET 10 and use the following example.

```csharp
using Cs2Grenades.Geometry;
using Cs2Grenades;

using var arena = new Source2MapArena(Cs2AssetLocator.ResolveGameRoot(null), "de_dust2");
var world = new ArenaThrowWorld(arena);
var spawn = arena.Summary.SpawnPoints.First(s => s.Enabled).FeetPosition;
if (!world.TryOrigin(spawn.ToVector3(), false, out var feet))
    throw new InvalidOperationException("Blocked spawn");
var physics = new GrenadePhysics(world, new PhysicsSettings());
var flight = physics.Simulate(NadeKind.Smoke, new ThrowInput(feet, -25, 0, 1, false), recordPath: true);
Console.WriteLine($"{flight.EndReason} at {flight.Position} after {flight.Seconds:F2}s");
```

## Accuracy and scope

Physics uses half-tick steps at 64 ticks/s, launch correction, hull sweeps, collision response and grenade-specific detonation rules. These are approximate models informed by observations of CS2 behavior. Moving players, changing doors, breakable entities and exact volumetric smoke propagation are outside the model. Verify lineups in game after map or game updates. The tests include synthetic collision worlds. They do not certify live accuracy.

## Build the Windows executable

After bootstrapping the repository, run the following command from the root.

```powershell
dotnet publish src/Cs2Grenades -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o bin/portable
```

Distribute `bin/portable/Cs2Grenades.exe` with a link to its corresponding source. The embedded notices in `viewer/licenses.txt` cover the bundled dependencies. Review them when updating packages or the runtime.
