# CS2 Grenade Simulator

**English** · [简体中文](README.zh-CN.md)

Pick a starting point and a target to find smoke, Molotov, HE and flashbang lineups. Compare trajectories in your browser using local CS2 map files. No running game or server plugin required.

## Windows x64

[Download Cs2Grenades.exe](https://github.com/unicbm/cs2-grenade-simulator/releases/latest/download/Cs2Grenades.exe) and double-click it. Keep the console open while using the planner. CS2 must be installed. The .NET runtime is included.

## Plan a throw

Switch between English and 简体中文 in the top left without losing the current view or lineups. The first visit builds a 3D scene from your installed map. Allow several minutes and a few GB of temporary space. Later visits use the local cache in `%LOCALAPPDATA%\Cs2Grenades\maps`. Use a browser with WebGL 2 enabled.

Use **A → ?** to sample throws from A. Click an amber dot to replay a landing. Use **? → B** to search for stands around B. Click a numbered green marker to view the throw. These searches sample a limited set of throws and positions. Shift-click to pick through markers.

1. Click a floor for **A** and a target surface for **B**. Select either letter to move that point.
2. Choose a grenade and select **Find lineups**. Click a result to replay its flight.
3. Use **First person** for the thrower's view, **Follow** to travel with the grenade, or **Free fly** to explore. Drag to look, use WASD to move and Q/E to descend or ascend. Press R to reset.

The map, lighting and effects are previews. A valid standing position may be unreachable in a match. Check lineups in game.

## First-person practice

Choose **First person** to start at A or the map spawn. Move with WASD, aim with the mouse, walk with Shift, crouch with C and jump with Space. Hold left or right mouse for a strong or soft throw, or both for medium strength. Release to throw. Press X for a jump throw, R to reset and Esc to use the controls. Click the scene to resume.

Press 4 or scroll to cycle grenades without leaving practice. Use 6 for HE, 7 for flash, 8 for smoke and 0 for Molotov. Hold to pull the pin before releasing. X coordinates the jump with the throwing motion. The first-person rig and animations are read from local CS2 files in memory.

Movement uses a 64 Hz static hull simulation. A throw inherits the simulated player velocity. Ladders, moving entities and exact live subtick input are outside this model. Automatic lineup search still tests stationary throws.

## Build from source

On Windows, install CS2, Git, PowerShell 7 and the .NET 10 SDK. Run these commands from the repository root.

```powershell
pwsh -File src/Geometry/bootstrap.ps1
dotnet test tests/Tests.csproj -c Release
dotnet run --project src/Cs2Grenades -c Release -- --map de_dust2
```

Open http://127.0.0.1:8718/.

If CS2 isn't detected, append `--cs2-root "D:\path\to\game\csgo"` to the last command. The simulation uses static geometry. Verify lineups in game.

[API and examples](API.md) · [AGPL-3.0-only](LICENSE) · [ValveResourceFormat (MIT)](src/Geometry/VRF-LICENSE)
