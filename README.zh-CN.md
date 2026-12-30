# CS2 Grenade Simulator

[English](README.md) · **简体中文**

选好站位和目标点，就能搜索烟雾弹、燃烧瓶、手雷和闪光弹的投法，在浏览器中对比飞行轨迹。模拟器读取本地 CS2 地图，无需启动游戏或安装服务器插件。

## Windows x64 便携版

[下载 Cs2Grenades.exe](https://github.com/unicbm/cs2-grenade-simulator/releases/latest/download/Cs2Grenades.exe)，双击即可启动。浏览器会自动打开，使用时请保持启动窗口开启。需要安装 CS2，已内置 .NET 运行时。

## 在三维场景中选点

左上角可切换简体中文和 English，切换时保留当前视角和投法。首次打开地图时，程序会从本机 CS2 提取模型和贴图。请预留几分钟和数 GB 临时空间。后续启动会复用 `%LOCALAPPDATA%\Cs2Grenades\maps` 中的缓存。浏览器需支持 WebGL 2。

选 **A → ?** 固定站位，点击「可达落点」，点橙点回放。选 **? → B** 固定目标，点击「反查站位」，点绿色编号查看投法。两种模式都只搜索部分候选。按住 Shift 点击可穿过标记重新选点。

1. 点击地面设置站位 **A**，再点击目标表面设置 **B**。要重新选点，先点击右侧的 A 或 B。
2. 选择道具，点击 **搜索投法**。点击候选投法可回放轨迹。
3. **第一人称** 查看瞄点，**跟随道具** 跟随飞行，**自由视角** 自由观察。拖动转向，WASD 移动，Q/E 下降或上升，R 复位。

画面、光照和道具效果为近似预览。站位有容身空间并不代表实战可达，请进游戏验证投法。

## 第一人称跑图

点击 **第一人称** 从 A 点开始，未选点时从出生点开始。鼠标瞄准，WASD 移动，Shift 静步，C 蹲下，空格跳跃。按住左键全力投、右键轻投、双键中投，松开出手。按 X 跳投，R 回到起点，Esc 释放鼠标，点击画面继续。

按 4 或滚轮循环切换道具，也可用 6 切手雷、7 切闪光弹、8 切烟雾弹、0 切燃烧瓶。手动跳投时按住投掷键完成准备，在起跳时松开。按 X 可自动衔接准备、起跳和出手。手臂、道具和动作从本机 CS2 文件读入内存。

移动按 64 Hz 模拟静态地图碰撞，试投会继承移动速度。暂不支持梯子、动态实体或完整的游戏内子帧输入。自动搜索仍只计算原地投法。

## 从源码构建

在 Windows 上安装 CS2、Git、PowerShell 7 和 .NET 10 SDK，然后在仓库根目录运行以下命令。

```powershell
pwsh -File src/Geometry/bootstrap.ps1
dotnet test tests/Tests.csproj -c Release
dotnet run --project src/Cs2Grenades -c Release -- --map de_dust2
```

打开 http://127.0.0.1:8718/ 。

如果未检测到 CS2，在最后一条命令末尾加上 `--cs2-root "D:\你的安装路径\game\csgo"`。模拟使用静态地图，请在游戏中验证投法。

[接口与示例](API.md) · [AGPL-3.0-only](LICENSE) · [ValveResourceFormat (MIT)](src/Geometry/VRF-LICENSE)
