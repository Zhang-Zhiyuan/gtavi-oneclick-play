# GTAVI 一键玩

在 Windows 上用键鼠或手柄游玩 GTA VI。顶部的「运行引擎」可选择 LarpCity 或 VODKA。首次打开默认使用 LarpCity，之后记住上次选择。

**[下载 Windows x64 启动器](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/latest/download/GTAVI-OneClick-Play-win-x64.exe)** · [版本记录](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases)

## 选择引擎

| | LarpCity | VODKA |
| --- | --- | --- |
| 显卡 | NVIDIA、AMD Radeon 各有对应版本 | GeForce RTX，部分 Radeon RDNA 2 及更新型号提供实验性 FSR 支持。处理器需支持 x86-64-v3 |
| 首次部署 | NVIDIA 和 AMD 均内置 v1.3.1 稳定版、v1.3.0 修改器兼容版和 v1.4-rc.1 候选版，均可离线安装 | 内置 v0.7.1 引擎。首次部署或缺少厂商运行库时需联网补齐 |
| 画面与操作 | 启动器提供显卡预设、光追、游戏语言、键鼠配置和硬件监控 | 同样提供显卡预设、光追和游戏语言，支持键鼠、自动识别、仅手柄、16:10 和超宽屏 |
| RTX 40 / 50 系插帧 | NVIDIA 官方，40 系 2×，50 系可请求至 6× | NVIDIA 官方 Streamline，40 系 2×，50 系可请求至 4×。实际倍率由显卡和驱动决定 |
| RTX 20 / 30 系插帧 | 可选内置的 DLSSG for SM86 或 FSR | 可选上游 MFG-Unlocker 的社区 DLSS 2× 至 4×，或 FSR 2× |
| 存档与工具 | 共享存档管理、硬件监控，v1.3.0 兼容版支持故事模式修改器 | 共享存档管理、硬件监控、运行日志，v0.7.1 起可用故事模式修改器 |

两套引擎共用游戏本体、剧情进度、游戏语言和修改器。在一边保存并退出游戏，到顶部选择另一套引擎即可继续。两边各自保留画面设置、键位和缓存，首次使用另一套引擎时会单独编译着色器。[LarpCity 发布页](https://github.com/larpcity/larp/releases) · [VODKA 功能与硬件要求](https://github.com/skuza-oss/vodka/blob/v0.7.1/README.md)

**使用 VODKA**　顶部选择「VODKA」，指定游戏本体目录和单独的 VODKA 目录，点「一键部署」。在「画面设置」调节预设、光追、插帧和帧率，再到「启动与监控 · 修改器」选择输入、语言和性能面板，点「保存并启动游戏」。[VODKA 官方稳定版](https://github.com/skuza-oss/vodka/releases/latest)

**VODKA 社区插帧**　RTX 20 / 30 系选择社区 DLSS-G 2× 后，启动器自动传入倍率、超分和 Reflex，并跳过 [MFG Unlocker 首次菜单](https://github.com/skuza-oss/vodka/blob/v0.7.1/launcher/src-tauri/src/process.rs#L253-L316)。插件默认跟随游戏，无需另选倍率。退格键用于返回，插件菜单改用 **Insert**，已自定义的其他键位会保留。[账号选择和加载画面可能暂时关闭插帧](https://github.com/skuza-oss/vodka/blob/v0.7.1/crates/larp-gpu/src/dlssfg.rs#L1810-L1814)，进入剧情后可按 **F9** 查看统计。切到后台也可能暂停插帧。

从启动器 1.17.2 起，插帧列表按当前引擎和显卡显示可用倍率。[VODKA 0.7.1 最高支持 4×](https://github.com/skuza-oss/vodka/blob/v0.7.1/crates/larp-gpu/src/dlssfg.rs#L1-L8)。启用插帧时，启动器会保留兼容的超分和 Reflex 设置，并隐藏冲突选项。关闭插帧后可以再次选择这些选项。旧版插件配置里有重复的菜单项时，启动器只修正 Windows 实际读取的第一项。

## 使用 LarpCity

1. 下载并运行启动器。Windows x64 单文件版自带 .NET 运行时、LarpCity 双平台稳定版与兼容版，以及 VODKA 引擎包。游戏本体需单独准备。
2. 在「安装与恢复」选择游戏本体目录，里面应有 `game_scarlett_master.exe`。首次部署时，再为 LARP 组件选一个空目录。已有 LARP 的玩家可直接选择现有组件目录。
3. 首次使用点击「一键部署」。要离线安装，在「安装与恢复」点「部署内置 v1.3.1」。如需故事模式修改器，在同一页点「修改器兼容版 v1.3.0」。启动器自动识别 AMD 和 NVIDIA，也可手动指定。切换版本会保留进度和个人设置。每个官方包都按文件长度和 SHA-256 校验。[v1.3.1 稳定版](https://github.com/larpcity/larp/releases/tag/v1.3.1) · [v1.3.0 兼容版](https://github.com/larpcity/larp/releases/tag/v1.3.0)
4. 在「画面设置」选择显卡预设或手动调整。「启动与监控 · 修改器」中可以设置键鼠、手柄、游戏语言和监控面板。点击「保存并启动游戏」后生效。首次启动游戏时，LARP 可能需要编译着色器。

两套引擎启动后，启动器会等待主窗口报告第一帧绘制。如果游戏提前退出，启动器会提示异常。等待约一分钟仍未检测到画面时，会显示进程仍在运行。点击「停止等待」或关闭启动器都不会结束已启动的游戏。两套引擎各自的编译和退出记录可在「启动与监控 · 修改器」中点「打开运行日志」查看。

**有画面但按键没反应**　LARP 首次启动会先准备菜单，选择继续游戏后还可能追加一批场景管线。启动器分别提示菜单可接收输入和场景管线已就绪。两次都需要引擎确认，队列暂时归零时会继续等待。编译期间可以查看剩余数量、变化和启动耗时。若 45 秒没有新进度，启动器会提示查看日志。停在菜单等待操作时不会报超时。

**VODKA 无法启动**　先检查游戏本体目录和所选插帧模式。更换显卡后若缺少社区插帧组件，可改用 FSR 2×、关闭插帧，或联网补齐组件。点击「读取异常记录」可以查看与故障位置对应的建议。若首次在新目录启动时出现提示重试的异常，先确认游戏退出，在原目录重试一次并保留现有缓存。

**查看异常**　在「启动与监控 · 修改器」中点「读取异常记录」，可查看该引擎最近记录的异常时间和错误码。启动时若进程在出画面前退出，启动器只附上时间和进程编号都符合本次启动的异常。历史记录可能来自此前的运行，单凭错误码无法确定故障原因。

实测 VODKA v0.5.5 在新目录首启时可能出现特定的 0x80000003 异常。若界面提示在原目录重试，请确认游戏已退出，再直接点「保存并启动游戏」。测试中同路径重试成功，具体原因尚未确定。

## 检查和安装更新

主窗口的「检查更新」会同时读取启动器和当前引擎的 GitHub Release。手动检查会立即联网。读取发布清单时遇到连接中断，程序会在本次检查的时限内重试。打开启动器和切换显卡或通道时，15 分钟内的成功检查结果可复用。GitHub API 受限时，程序会改读 GitHub 官方发布页和附件校验值。

- **启动器**　有新正式版时，点击「更新并重启启动器」。请先保存需要保留的设置。程序校验 Windows x64 EXE 的大小、SHA-256 和产品版本，原位替换并重新打开，保留原文件名。新版启动失败退出时会还原上一版。
- **LARP**　选择显卡和更新通道，点击「一键更新」。从 v1.3.0 升至 v1.3.1 后，首次启动会完整重编译着色器。若已启用故事模式修改器，升级前会询问是否暂停加载。若想继续使用修改器，可保留 v1.3.0，或在「安装与恢复」点「还原上一版」找回原版本及其缓存。没有还原点也可以手动部署兼容版。
- **试用 LARP 候选版**　在「安装与恢复」点击「候选版 v1.4-rc.1」并确认。候选版首次启动需要重编着色器，可能耗时较久。日常使用仍推荐稳定版。点击「切回稳定版 v1.3.1」可以离线切回，使用修改器请切回 v1.3.0。只切换更新通道不会安装或更换引擎。[候选版发布说明](https://github.com/larpcity/larp/releases/tag/v1.4-rc.1)
- **VODKA**　联网检查后可安装更新的正式版。检查失败或仍在等待时，可直接使用[内置 v0.7.1](https://github.com/skuza-oss/vodka/releases/tag/v0.7.1)。更换版本后会单独编译着色器。可在「安装与恢复」选择与当前发布记录匹配的 ZIP，启动器会核对大小和 SHA-256。更新会保留上一版，回退前会重新校验文件。自动清理只处理已登记且不属于当前版和回退版的可识别旧缓存，也可以先预览再清理。本机版本较新或同版本安装包校验值不同时，启动器保留现有版本。点击「校验并修复」会按安装清单核对文件，尽量复用已校验的运行库，缺失的组件由上游脚本联网补齐。游戏本体、存档和缓存均独立于版本文件。

下载启动器或引擎发布包时，连接中断后会在本次操作内自动重试。服务器支持续传时会从中断位置继续。写入目标文件前会核对完整长度与 SHA-256。

## 画面、操作与语言

「画面设置」集中管理显卡预设、分辨率、超分、插帧、基础帧率和主机画面配置。展开「光追与画面细节」可调太阳和局部光追阴影、光追加速结构、动态与远处阴影、全局光照、反射、体积、纹理及流送预算。光追、光照、反射和体积为 LARP 实验项。[上游画面设置](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-game/src/settings.rs)

| 显卡预设 | 输出 / 超分 | 主机配置 | 光追阴影 / 纹理 | 典型显卡 |
| --- | --- | --- | --- | --- |
| 轻量 | 1080p / 平衡 | Series S | 低，纹理降两级，流送 1500 MiB | RTX 3050 6 GB、RX 6500 XT |
| 均衡 | 1080p / 质量 | Series S | 低，纹理降一级，流送 2500 MiB | RTX 3060、RX 6600 XT |
| 清晰 | 1440p / 质量 | Series S | 中，动态光追阴影开启，完整纹理 | RTX 2080 Ti、RTX 4070、RX 6700 XT |
| 高画质 | 4K / 质量 | Series X | 高，动态和远处光追阴影开启，完整纹理 | RTX 4080、RX 7900 XTX、RX 9070 XT |

启动器按目标显卡的型号和 DXGI 报告的专用显存推荐档位。显存较少或使用移动显卡时，推荐值会更保守。RTX 使用 DLSS 超分，Radeon 使用 FSR。前三档默认关闭插帧。4K 档在符合条件的显卡上使用 2× 插帧。RTX 40/50 系开启插帧时固定使用 NVIDIA 官方 NGX，其他受支持显卡的 4K 预设使用 FSR。实际帧率随场景和硬件变化。[上游显存配置参考](https://github.com/larpcity/larp/blob/v1.3.0/docs/setup-and-quickstart.md)

RTX 40 系可选官方 DLSS 2×，RTX 50 系可请求官方 2× 至 6×。LARP 会按本机驱动报告的能力限制实际倍率。从 RTX 20/30 系换卡后，启动器会将已启用的社区插帧切到官方后端，并按新卡调整倍率。原先关闭插帧的配置继续关闭。[NVIDIA DLSS 硬件支持](https://www.nvidia.com/en-us/geforce/technologies/dlss/) · [LARP 原生倍率限制](https://github.com/larpcity/larp/blob/f2d29fea48a920b608c2e750d25ebfe06e0288c2/crates/larp-gpu/src/dlssfg.rs)

已有安装打开时读取当前设置。选档或点击「套用本机推荐」会填入可编辑的画面选项，保留已有基础帧率上限，点击「保存设置」或「保存并启动游戏」后写入。手调画质后会显示「自定义」。全新安装会预选本机推荐，轻量档首次以 30 FPS 起步，其余档为 60 FPS。

在游戏里按 F10 修改画面设置后，切回启动器时会重新读取已写入磁盘的选项。启动器里尚未保存的改动会保留。两边改了同一项时，点击保存会采用启动器中的选择。所选分辨率与主屏比例不符时，界面会提示黑边可能出现在哪一侧。

### RTX 20 / 30 系社区 DLSS 帧生成（启动器 1.10.0 起）

在「画面设置 → 插帧」选择「社区 DLSS-G 2×」，再点「保存并启动游戏」。需要 Windows 硬件加速 GPU 计划、NVIDIA R580 或更新驱动、支持 Streamline 的 NVIDIA 版 LARP，以及已启用的 DLSS 或 FSR 超分。完整启动器内置 DLSSG for SM86 0.4.3-bugfix2 和 NVIDIA Streamline 2.14.16，首次启用可离线部署。选择「关闭」或「FSR 2×」后，社区组件在下次启动时停用。[社区组件](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.3-bugfix2) · [NVIDIA Streamline](https://github.com/NVIDIAGameWorks/Streamline/releases/tag/v2.14.16) · [LARP 接入说明](https://github.com/larpcity/larp/blob/v1.3.0/docs/setup-and-quickstart.md#6-mfg-unlocker-and-streamline-dlss-frame-generation)

2× 在相邻基础帧之间请求生成一帧，3× 到 6× 分别请求生成两到五帧，在菜单中标为实验选项。生成额外帧也会占用 GPU，实际显示帧率还受场景和显示器刷新率影响。使用键鼠可以先试 2×。LARP 在使用 Streamline 插帧时会启用 Reflex。运行日志会记录接受或拒绝的倍率、回退、显存警告和初始化失败。[LARP 帧生成实现](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-gpu/src/slfg.rs) · [LARP Reflex 实现](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-gpu/src/reflex.rs)

RTX 2080 Ti 在约 60 Hz 主屏上的一次逐档实测中，游戏输出 1080p，使用 DLSS 质量和同一室内剧情存档。PresentMon 记录的 4 秒稳定段平均送屏帧率为关闭 22 FPS、FSR 2× 35 FPS、社区 DLSS-G 2× 45 FPS、3× 56 FPS、4× 到 6× 约 59 FPS。社区各档日志分别记录到每个基础帧生成 1 至 5 帧。切入游戏时的短暂停顿计入发布记录的整段平均值。[逐档数据与测试条件](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/tag/v1.10.2)

| 设置 | 可调整的内容 |
| --- | --- |
| 画面 | 输出分辨率、DLSS 或 FSR 超分辨率、画质档位、插帧、基础帧率上限、锐化、Reflex 和动态模糊。可用的插帧选项取决于显卡。 |
| 操作 | 键鼠模式启用直接鼠标视角与键盘按键提示，也可切换到手柄。 |
| 故事模式修改器 | 在游戏内打开中文菜单，使用角色整备、车辆救援、传送、时间天气和通缉等功能。启动器可更改菜单呼出键。 |
| 游戏语言 | 简体中文、繁體中文和 English。更改会在下次启动时应用到游戏菜单和剧情字幕。已有游戏语言配置会在切换前备份到 LARP 目录下的 `backups`。旧版语言存档会保留同一槽位中的其他设置。 |

**启动车辆的双摇杆提示**　在提示两个摇杆向内的点火步骤，鼠标保持静止，同时按住 **D + J**。D 对应左摇杆向右，改过「向右移动」时用自己的绑定键。右摇杆向上、向左、向下、向右分别用 **I、J、K、L**。按下右摇杆是另一项操作，默认用 C。通过启动器运行内置 NVIDIA / AMD v1.3.0 时，游戏的静态方向键帽会显示这些按键。带动画的摇杆图形可能保留原样。[LARP 键鼠输入实现](https://github.com/larpcity/larp/blob/f2d29fea48a920b608c2e750d25ebfe06e0288c2/crates/larp-hle/src/modules/gameinput/mouse.rs)

### 默认键鼠对照

这张表对应启动器随附的 `keyboard-default.ini` 和游戏内的 Default 手柄布局。在 F10 经典面板的 Controls 页，蓝色一列显示当前生效的键位。选中一项后，下方的 Classic PC preset 显示在 F10 重置到经典预设后会用的键。游戏会在启动时生成静态键帽，改键或切换输入设备后，重启游戏即可刷新。步行、驾驶和飞行可能复用同一个手柄图标，具体动作看当前场景。

| 场景 | 默认操作 |
| --- | --- |
| 步行 | WASD 移动，Shift 冲刺，按住 G 慢走，空格跳跃或攀爬，Ctrl 蹲下。 |
| 战斗与互动 | 左键射击，右键瞄准，X / Z 分别是这两个动作的键盘备选。鼠标中键或 B 近战，Q 掩体，按住 Tab 打开武器轮盘。F 或 E 上下车或执行画面中的 Y 互动。 |
| 视角与菜单 | C 回头，Caps Lock 同时按下两根摇杆。Enter 确认，Backspace 返回，Esc 或 P 暂停，M 或 V 对应手柄 View。方向键导航，T 打开手机。 |
| 普通驾驶 | W 油门，S 刹车或倒车，A / D 转向，空格手刹，G 喇叭，H 车灯，Q 载具菜单或电台。启用键盘驾驶时，Shift / Ctrl 控制前后倾斜。 |
| 吊车臂（MOVE ARM） | 在驾驶位分别按住 Shift 或 Ctrl。v1.3.1 的键帽可能只显示步行用的 W/S，内置 v1.3.0 的共用键帽会在小汽车旁标出驾驶键。也可按住主键盘 5 或鼠标侧键 4 上下拖动。 |
| 双摇杆解谜 | I 上、J 左、K 下、L 右。需要用鼠标拖动时，鼠标侧键 4 或主键盘 5 控制左摇杆，侧键 5 或主键盘 6 控制右摇杆。双摇杆同时向内的默认组合是 D + J。 |
| 飞机或直升机驾驶席 | Shift / Ctrl 增减推力，W / S 压低或抬高机头，A / D 横滚，Q / E 偏航，空格开火，G 收放起落架。打开 Num Lock 后，小键盘加减号可调推力，8 / 5 调俯仰，4 / 6 横滚，7 / 9 偏航，0 开火。 |

Radeon 版优先使用 FSR，可选 FSR 2× 插帧。已有配置中的 DLSS 会在保存时转换成 FSR。要更换已安装的显卡版，到「安装与恢复」选好平台后点「切换显卡版」。原版的运行文件和着色器缓存会进入还原点，游戏进度保存在原目录。

启动器默认在成功更新、校验修复或还原 LARP 后清理旧版缓存。「安装与恢复 → 旧版缓存」可关闭自动清理，或先查看可以清理的文件数量和大小，再决定是否立即清理。当前版本和最近一份可回退的缓存会完整保留。清理范围仅限有还原记录的旧目录中格式可识别的着色器、图形管线和 DirectStorage 缓存。更早的版本仍可还原，首次启动时可能需要重新编译。游戏运行或安装待恢复时暂停清理，存档、还原文件、修改器、自定义文件和系统显卡缓存均保留。

**基础帧率上限**控制插帧前的渲染目标。可选 30、40、60 FPS 或常见高刷档，如 90、120、144、165、240 和 360 FPS，也可直接输入 61–1000 的整数。点击「保存并启动游戏」后生效。实际帧率取决于场景与硬件。两份 v1.3.0 配套运行程序均支持键鼠提示修正。Radeon 原生支持高帧率，NVIDIA 在高于 60 FPS 时启用配套帧时钟，保留较慢的过场节奏。启动器只为匹配版本及 SHA-256 的原版使用配套组件。高帧率保存在每个安装目录的 `.larp-manager/frame-rate.ini`，原版 `.cmd` 仍可用 60 FPS 启动。[NVIDIA 版上游帧时钟问题](https://github.com/larpcity/larp/issues/2447) · [Radeon 帧时钟](https://github.com/larpcity/larp/blob/5abf5e339654a07935ed4b27d3a696c1d3f61f0c/crates/larp-gpu/src/frame.rs)

**主机画面配置**决定游戏使用哪台 Xbox 的图形和内存预设。手选输出分辨率优先，两种配置都可以单独设置帧率。手动流送预算作为上限使用，游戏会取它与主机预算中较低的值。[上游画面说明](https://github.com/larpcity/larp/blob/v1.3.0/docs/faq.md) · [上游配置指南](https://github.com/larpcity/larp/blob/v1.3.0/docs/setup-and-quickstart.md)

| 主机画面配置 | 默认输出 | 默认纹理和几何流送预算 | 如何选择 |
| --- | --- | ---: | --- |
| Xbox Series S | 1920 × 1080 | 3977 MiB | 显存压力较低，6–12 GB 显卡可优先选 S。 |
| Xbox Series X | 3840 × 2160 | 6236 MiB | 可驻留更多场景细节，16 GB 及以上显卡可优先试 X。 |

## 启动与监控 · 修改器

VODKA 的「操作方式」有三档。「键鼠」开启直接鼠标视角与键盘提示，「自动识别」随当前设备切换提示，「仅手柄」关闭键鼠映射。首次使用会沿用已保存的操作和监控偏好。之后可分别保存。按 **F10 → Controls** 修改 VODKA 的键位，**F6** 锁定或释放鼠标。切回启动器后，未手动改动的画面选项会同步读取 F10 的保存结果。

紧凑硬件面板默认贴在游戏画面右侧中段，为顶部导航、通缉星和现金留出空间。在「启动与监控 · 修改器」的「硬件面板位置」可以切换到左侧中段，下次启动游戏时生效。游戏帧率和帧时间取自当前引擎的游戏窗口。NVIDIA 显卡通过 NVML 读取，Radeon 通过 AMD 驱动自带的 ADLX 读取。监控按驱动实际提供的传感器显示功耗、温度、利用率和显存，Radeon 的整卡与芯片功耗分别标注。若 MSI Afterburner 正在提供 CPU 功耗，面板也会显示该读数。可点「读取当前硬件数据」预览。[AMD ADLX](https://gpuopen.com/adlx/)

小窗口下硬件面板会自动缩小，较长的显卡名称会换行显示。紧凑面板显示游戏渲染的基础帧率。选择「详细帧率（含插帧）+ 硬件」或在游戏中按 F9，可查看游戏的插帧统计。Streamline 模式下，面板依据基础帧率和运行库报告的倍率计算数值。要测显示器实际收到的帧数，可用 PresentMon 的显示时间记录。也可以在启动器选择「仅精简帧率」或「关闭自动显示」。[上游帧率统计](https://github.com/larpcity/larp/blob/v1.3.0/crates/larp-gpu/src/overlay/perf.rs) · [PresentMon 指标定义](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md)

### 故事模式修改器

LarpCity 兼容版 v1.3.0 与 VODKA v0.7.1 共用修改器、启用状态、快捷工具和菜单呼出键。选好引擎后，在「启动与监控 · 修改器」顶部点「修改器设置」即可跳到对应位置。只装 VODKA 也能安装和管理修改器。VODKA 使用原生插件目录，已有其他加载器或同名插件时会提示冲突。请先保存进度、退出游戏，再重新启动以加载插件。[Kerosene 兼容说明](https://github.com/ACDevkit/Kerosene/releases/tag/v0.10.1-alpha)

在「启动与监控 · 修改器 → 故事模式修改器」点「安装并启用」。首次安装会下载作者的 Kerosene 0.10.1-alpha 并核对 SHA-256。进入故事模式后按 **Home** 呼出菜单，再按一次收起。方向键选择，**Enter** 确认，**Backspace** 返回。Xbox 手柄按住 **RB** 再按 **十字键左**。若改过快捷键，以启动器显示的呼出键为准，也可在退出游戏后通过「应用呼出键」更改。支持配套 NVIDIA 和 AMD 版 LARP v1.3.0。[作者发布页](https://github.com/ACDevkit/Kerosene/releases/tag/v0.10.1-alpha)

F5 和 F8 与游戏的步行及载具视角快捷键冲突，启动器不再提供这两个新绑定。已有配置继续保留。若呼出菜单时意外触发游戏操作，可选 **Home** 并点击「应用呼出键」。

游戏里打开 **扩展 → 一键玩快捷工具**。已启用旧版修改器的用户用新版启动器启动一次游戏即可离线补齐此页。

游戏黑屏加载或切换角色时，快捷工具会提示等待。画面恢复并能控制角色后可再次使用。

| 快捷工具 | 实际效果 |
| --- | --- |
| 刷枪 | 用左右键选择武器，再选「领取所选武器」按 Enter。可选 Girardi ES18、Klose K17、Girardi AZ1200、Vom Feuer VF5、Kozlov KZ-59 和 Fairview FF-50。菜单会核对当前角色的库存，已拥有的武器会提示。 |
| 刷车 | 用左右键选择车型，再选「生成所选载具」按 Enter。可选 Banshee、Tempesta、Dominator、Sultan、Bison 和 Carbon RS。优先在角色前方约八米生成，前方被占用时会检查两侧和后方。玩家保留原来的座位。 |
| 出行整备 | 恢复角色生命、耐力及该角色当前可用的体能状态，乘车时一并检修和清洗当前载具。 |
| 清除当前通缉 | 一次清除当前星级，之后仍会按游戏规则重新触发。 |
| 检修并清洗座驾 / 停车并扶正座驾 | 乘车时可检修引擎、车身、油箱和轮胎并清洗车身，也可停住载具、保留朝向并扶正。下车后使用会提示先进入载具。 |
| 四档时间与还原 | 切到 07:00、12:00、19:00 或 00:00。同次游玩中可还原到首次调整前的时、分、秒。 |

刷枪通过一键玩的「保存并启动游戏」连接到故事模式。如果 Kerosene 的 `lab.run` 已被其他脚本占用，可从主菜单的「武器」领取。刷车直接使用游戏模组接口。完整车型目录在主菜单的「生成载具」。

快捷工具会保留原枪。同类枪位已满时，请先在游戏里手动腾出一个枪位，再领取所选武器。领到的枪可以在武器栏或库存里核对。

主菜单还提供 **玩家 → 无敌模式 / 现金与银行 / 通缉等级**、**武器 → 弹药 → 无限弹药 / 无需换弹**，以及生成载具、传送与书签、天气、保镖与衣柜。[Kerosene 菜单说明](https://kerosene.gg/docs/)

钱包、储藏现金和 BuckMe 银行余额分别记录。在没有可写银行资金记录的存档中，增加银行余额可能会显示「请给钱包加钱」。给钱包加钱只会改变钱包余额。可重新打开「现金与银行」核对各项金额。

若只想消除眼前的星级，可用快捷工具「清除当前通缉」。原版主菜单的「永不通缉」会持续将通缉上限设为零。若开启前上限是六星，关闭后上限会回到五星。

在启动器点「停用修改器」后，下次启动游戏时生效。若在游戏里单独关闭过快捷工具，可在「扩展 → 扩展设置」重新启用。切回启动器时，呼出键与扩展状态会重新读取。

若切换准星、雷达后发现修改器重启时语言或自定义按键丢失，使用新版启动器启动一次已启用修改器的游戏，即可修复这类配置首行损坏，并保护后续的设置。

首次安装会保留一份通过 SHA-256 校验的 2.6 MiB 原版安装包，之后可离线修复主菜单。快捷工具也能单独离线升级或修复。修复会补回缺少的资源，并保留自定义热键、收藏、载具清单、主题和翻译。替换损坏的已安装快捷工具前，原文件会备份到 `.larp-manager/kerosene/backups`。

快捷工具为本项目的开源 Kerosene 扩展。开发者可用 Windows x64 MinGW-w64 对上游 v0.10.1-alpha 源码运行 `./trainer/Build.ps1 -KeroseneSource <源码目录> -Test`，构建扩展并执行动作测试。[源码](trainer/quick-tools.cpp) · [第三方许可](trainer/NOTICE.txt)

## 存档管理

选任一引擎，打开「存档管理」即可查看相同的剧情槽位、玩家资料和游戏语言配置。共享存档位于所选 LarpCity 目录的 `data/7952987A/saves` 下。只安装 VODKA 时也会使用这个位置，以后安装 LarpCity 就能直接继续。游戏运行时可以刷新列表。导入、导出或用另一引擎开始游玩前，请先正常退出当前游戏。

首次连接会合并已有槽位。同名且内容不同的槽位都通过校验时，采用保存时间较晚的一份，时间相同则沿用 LarpCity 的版本。如果 LarpCity 的同名存档内容校验失败，优先使用通过校验的 VODKA 存档。打开「自动备份」可以找到另一份的 ZIP。校验失败的原件会单独打包，避免影响其他槽位的恢复。原来的 VODKA 存档目录还会保存在 VODKA 的 `backups/shared-saves` 下。连接完成后，两套引擎直接读写同一份原生存档。VODKA 需要位于支持 Windows 目录联接的本机磁盘，例如 NTFS。

迁移磁盘后如果共享目录联接丢失，启动器会从上次登记的位置找回原存档。发现原存档目录不可用时会暂停连接。请先接回原磁盘或恢复该目录，再重试。

### 启动前备份与恢复

默认开启「启动游戏前自动备份」。使用任一引擎点击「保存并启动游戏」时，会在游戏启动前检查共享存档，内容变更后生成一份带校验的 ZIP。两套引擎共用最近 5 份，保存在 LARP 目录的 `backups/saves/play`。备份失败会询问是否跳过本次备份，默认取消启动。

- **刚退出游戏就要备份**　点「立即备份」。即使关闭自动备份也能使用。没有存档或与最近一份内容一致时会跳过。关闭开关不会删除历史备份。
- **删除进度备份**　退出游戏，在「存档管理 → 进度备份」选择时间，点「删除备份…」。可以逐份勾选、全选，或点「只选旧备份」保留最新一份。核对数量和大小后点「永久删除」。删除不会经过回收站。当前游戏进度、手动导出的 ZIP、导入和合并前的备份会保留。若仍开启自动备份，清空后下次启动会重新备份。
- **找回之前的进度**　在「存档管理」按时间选择备份，点「预览与恢复」。默认只勾选剧情槽位。可再勾选玩家资料或游戏语言，确认后才写入。恢复前另存同名槽位，预览后若本机存档有变化会停止恢复。
- **修复不完整的槽位**　当某个槽位缺少数据文件或清单损坏，且界面提示可以修复时，选择含同名槽位的完整备份。每次只修复一个槽位，原文件保留在原处，恢复的进度作为新版本写入。两套引擎都能读取恢复后的进度。
- **长期保留进度**　用「导出全部」另存到其他位置。手动导出、首次合并和导入前的备份不计入上述 5 份。轮换只清理登记过且内容仍与校验值一致的普通文件。索引不可读时，可从「打开自动备份」的 `play` 文件夹手动选择 ZIP 导入。

### 导入、导出与迁移

- **备份进度**　选中剧情槽位后点「导出所选存档」。要迁移到另一台电脑，点「导出全部」，把生成的 ZIP 复制到新电脑即可。
- **恢复存档**　点「导入存档包」选择启动器生成的 ZIP，核对导入时间和本机时间，再勾选要恢复的条目。只想换剧情进度时，单选剧情槽位即可。新安装可以直接导入第一份存档。
- **导入原生存档**　点「导入原生文件夹」选择备份里的 `saves` 文件夹、游戏配置文件夹或单个槽位。单个 `v数字` 版本目录也可导入。普通 ZIP 压缩的原生文件夹可先解压。
- **找回覆盖前的进度**　每次导入前，已有的同名槽位会自动备份到当前 LARP 目录的 `backups/saves`。点「打开自动备份」即可找到对应 ZIP，再用「导入存档包」恢复。

启动器会核对存档包的游戏标识、文件清单和 SHA-256，并验证已识别的游戏存档校验值。游戏保留多个版本时，列表读取最新的完整版本。[LARP 存档格式](https://github.com/larpcity/larp/blob/v1.2.4/crates/larp-hle/src/modules/xgamesave.rs)

## 从源码构建

在 Windows 上安装 .NET 8 SDK 后，用 PowerShell 7 运行下列命令。准备脚本校验六份 LARP 官方 ZIP、VODKA 便携包、两份键鼠运行组件及 DLSSG for SM86 与 Streamline 组件。可用 `-SourceDirectory` 指定含这十一个文件的本地目录以离线构建。VODKA 包可使用上游文件名 `vodka-win64.zip`。六份 LARP ZIP 的相同数据只存一次，部署时还原原始 ZIP 并重新校验。[稳定版](bundles/stable.json) · [兼容版](bundles/compatible.json) · [候选版](bundles/preview.json) · [VODKA](bundles/vodka.json) · [插帧组件](bundles/community-dlssg.props)

```powershell
.\bundles\Prepare.ps1
dotnet publish .\LarpManager.csproj -c Release -r win-x64 --self-contained true -o .\artifacts\publish
```

生成的单文件程序位于 `artifacts\publish\GTAVI 一键玩.exe`。

运行 `dotnet run --project tests/SaveChecks.csproj -c Release` 可在临时安装目录测试存档导入、导出与中断恢复。
准备好上述组件后，追加 `-- --runtimes` 可测试离线部署、平台切换、键鼠组件、社区插帧、帧率设置和还原。

## 许可证

启动器源码采用 MIT 许可证。内置的 LarpCity 和 VODKA 引擎采用 GPL-3.0-or-later，保留原包和许可。以下链接对应七份构建的上游源码。[启动器 MIT 许可证](LICENSE) · [.NET 第三方声明](THIRD-PARTY-NOTICES.txt) · [LARP 1.3.1 NVIDIA](https://github.com/larpcity/larp/tree/01a5913403c77f5f86823079791e963f92998daf) · [LARP 1.3.1 AMD](https://github.com/larpcity/larp/tree/87f901788e88df0760a3dc486fed022a2755e2e5) · [LARP 1.3.0 NVIDIA](https://github.com/larpcity/larp/tree/f2d29fea48a920b608c2e750d25ebfe06e0288c2) · [LARP 1.3.0 AMD](https://github.com/larpcity/larp/tree/5abf5e339654a07935ed4b27d3a696c1d3f61f0c) · [LARP 1.4 RC1 NVIDIA](https://github.com/larpcity/larp/tree/5bbbfdb640449938b346cba9bf7888d7ef223085) · [LARP 1.4 RC1 AMD](https://github.com/larpcity/larp/tree/82da929b31678ecbf96b4ce0f248f627204ac426) · [VODKA 0.7.1](https://github.com/skuza-oss/vodka/tree/0585b4086b34ce767e0e2e16274ddab240ceba9a)

附带的两份键鼠运行程序以各自平台的 v1.3.0 源码构建，采用 GPL-3.0-or-later。两版均应用键帽和游戏窗口选择补丁，NVIDIA 版还应用帧时钟补丁。发布附件提供对应源码和补丁，构建流程固定上游提交并测试窗口选择、键帽与输入。[键帽补丁](bundles/keyboard-prompts.patch) · [窗口选择补丁](bundles/presentation-window.patch) · [帧时钟补丁](bundles/high-fps.patch) · [Windows 构建步骤](.github/workflows/high-fps.yml)

社区 DLSS-G 组件包含 sdli1995 的适配程序、来自 NVIDIA 计算内核的二进制资源，以及 NVIDIA 的运行库和 Streamline 插件。各部分沿用上游许可。启用后，组件原始声明随文件部署在 LARP 安装目录的 `.larp-manager/dlssg` 下。[社区组件第三方声明](https://github.com/sdli1995/dlssg_for_sm86/blob/0.4.3-bugfix2/THIRD_PARTY_NOTICES.txt) · [Streamline 许可](https://github.com/NVIDIAGameWorks/Streamline/blob/v2.14.16/license.txt)
