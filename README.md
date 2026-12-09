# GTAVI 一键玩

在 Windows 上用键鼠或手柄通过 LARP 游玩 GTA VI。启动器可以部署和更新 LARP，调整光追阴影、超分辨率与插帧，在游戏中显示帧率、功耗和显存占用，并切换菜单和剧情字幕的语言。

**[下载 Windows x64 启动器](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/latest/download/GTAVI-OneClick-Play-win-x64.exe)** · [版本记录](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases)

## 开始游玩

1. 下载并运行启动器。Windows x64 单文件版自带 .NET 运行时，当前对接 LARP 的 Windows NVIDIA 完整包。
2. 在「安装与恢复」选择游戏本体目录，里面应有 `game_scarlett_master.exe`。首次部署时，再为 LARP 组件选一个空目录。已有 LARP 的玩家可直接选择现有组件目录。
3. 首次使用点击「一键部署」。启动器会从 LarpCity 获取对应版本的完整包并核验 SHA-256。已有安装可以检查更新或修复运行文件，升级后还可以还原上一版。[LARP 上游发布页](https://github.com/larpcity/larp/releases)
4. 打开「画面与启动」，选好画面、操作方式和游戏语言后点击「保存并启动游戏」。首次启动游戏时，LARP 可能需要编译着色器。

## 画面、操作与语言

| 设置 | 可调整的内容 |
| --- | --- |
| 画面 | 输出分辨率、DLSS 或 FSR 超分辨率、画质档位、插帧、基础帧率上限、锐化、Reflex 和动态模糊。可用的插帧选项取决于显卡。 |
| 操作 | 键鼠模式启用直接鼠标视角与键盘按键提示，也可切换到手柄。 |
| 游戏语言 | 简体中文、繁體中文和 English。更改会在下次启动时应用到游戏菜单和剧情字幕。已有游戏语言配置会在切换前备份到 LARP 目录下的 `backups`。 |

## 光追与监控

在「光追与监控」中，可以分别调节太阳和局部光源的光追阴影质量，开关动态物体和远处灯光的光追阴影。另有光追加速结构、全局光照、反射、体积效果和纹理细节。点击「保存并启动游戏」后生效。LARP 将其中的光追、光照、反射和体积选项列为实验项，具体画面变化取决于场景。[上游画面设置](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-game/src/settings.rs)

默认的紧凑面板显示在游戏右上角。游戏帧率和帧时间取自 LARP 游戏窗口，显卡功耗、温度、利用率和整卡显存占用来自 NVIDIA 驱动。若 MSI Afterburner 正在提供 CPU 功耗，面板还会显示该传感器的瓦数。可在启动器点击「读取当前硬件数据」预览本机读数。

要同时看基础帧率和插帧后的帧率，请选择「详细帧率（含插帧）+ 硬件」。F9 可在游戏内切换 LARP 的统计面板。也可以在启动器选择「仅精简帧率」或「关闭自动显示」。[上游帧率统计](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-gpu/src/overlay/perf.rs)

## 从源码构建

在 Windows 上安装 .NET 8 SDK 后，可以在仓库根目录用 PowerShell 构建。

```powershell
dotnet publish .\LarpManager.csproj -c Release -r win-x64 --self-contained true -o .\artifacts\publish
```

生成的单文件程序位于 `artifacts\publish\GTAVI 一键玩.exe`。

## 许可证

启动器源码采用 MIT 许可证，Windows 版所用 .NET 组件的许可和声明随版本提供。[MIT 许可证](LICENSE) · [.NET 第三方声明](THIRD-PARTY-NOTICES.txt)
