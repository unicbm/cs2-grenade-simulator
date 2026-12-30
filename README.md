# CS2 Grenade Simulator

**English** · [简体中文](README.zh-CN.md)

Pick a starting point and a target to find smoke, Molotov, HE and flashbang lineups. Compare trajectories in your browser using local CS2 map files. No running game or server plugin required.

## Quick start

On Windows, install CS2, Git, PowerShell 7 and the .NET 10 SDK. Run these commands from the repository root.

```powershell
pwsh -File src/Geometry/bootstrap.ps1
dotnet test tests/Tests.csproj -c Release
dotnet run --project src/Cs2Grenades -c Release -- --map de_dust2
```

Open [the lineup planner](http://127.0.0.1:8718/). A starts at a spawn. Click the map to place target B, adjust Z for the correct floor, then select **Find lineups**.

If CS2 isn't detected, append `--cs2-root "D:\path\to\game\csgo"` to the last command. The simulation uses static geometry. Verify lineups in game.

[API and examples](API.md) · [AGPL-3.0-only](LICENSE) · [ValveResourceFormat (MIT)](src/Geometry/VRF-LICENSE)
