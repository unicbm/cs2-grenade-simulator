# CS2 Grenade Simulator

[English](README.md) · **简体中文**

选好站位和目标点，就能搜索烟雾弹、燃烧瓶、手雷和闪光弹的投法，在浏览器中对比飞行轨迹。模拟器读取本地 CS2 地图，无需启动游戏或安装服务器插件。

## Windows x64 便携版

[下载便携版 ZIP](https://github.com/unicbm/cs2-grenade-simulator/releases/latest/download/cs2-grenade-simulator-win-x64.zip)，完整解压后双击 `Cs2Grenades.exe`。浏览器会自动打开，使用时请保持启动窗口开启。需要安装 CS2，已内置 .NET 运行时。

## 从源码构建

在 Windows 上安装 CS2、Git、PowerShell 7 和 .NET 10 SDK，然后在仓库根目录运行以下命令。

```powershell
pwsh -File src/Geometry/bootstrap.ps1
dotnet test tests/Tests.csproj -c Release
dotnet run --project src/Cs2Grenades -c Release -- --map de_dust2
```

打开[道具工作台](http://127.0.0.1:8718/)。站位 A 默认为出生点。点击地图设置目标 B，按所在楼层调整高度 Z，再点击 **Find lineups** 搜索投法。

如果未检测到 CS2，在最后一条命令末尾加上 `--cs2-root "D:\你的安装路径\game\csgo"`。模拟使用静态地图，请在游戏中验证投法。

[接口与示例](API.md) · [AGPL-3.0-only](LICENSE) · [ValveResourceFormat (MIT)](src/Geometry/VRF-LICENSE)
