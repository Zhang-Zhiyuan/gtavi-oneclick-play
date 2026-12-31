# GTAVI 一键玩

在 Windows 上用键鼠或手柄游玩 GTA VI。顶部的「运行引擎」可选择 LarpCity、VODKA 原版、Vodka Continued、Vodka Reborn、Anachronic、Clancy、LMB、TEQUILA 或 EMU-XBOX。首次打开默认使用 LarpCity，之后记住上次选择。

**[下载 Windows x64 启动器](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/latest/download/GTAVI-OneClick-Play-win-x64.exe)** · [版本记录](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases)

## 选择引擎

| | LarpCity | VODKA |
| --- | --- | --- |
| 显卡 | NVIDIA、AMD Radeon 各有对应版本 | GeForce RTX，部分 Radeon RDNA 2 及更新型号提供实验性 FSR 支持。处理器需支持 x86-64-v3 |
| 首次部署 | 内置 v1.4.0 正式版，可离线安装 NVIDIA 或 AMD 版 | 内置 v0.9.2 正式版引擎。首次部署或缺少厂商运行库时需联网补齐 |
| 画面与操作 | 启动器提供显卡预设、光追、游戏语言、键鼠配置和硬件监控 | 同样提供显卡预设、光追和游戏语言，支持键鼠、自动识别、仅手柄、16:10 和超宽屏 |
| RTX 40 / 50 系插帧 | NVIDIA 官方，40 系 2×，50 系可请求至 6× | NVIDIA 官方 Streamline，40 系 2×，50 系可请求至 4×。实际倍率由显卡和驱动决定 |
| RTX 20 / 30 系插帧 | 可选内置的 DLSSG for SM86 或 FSR | 可选上游 MFG-Unlocker 的社区 DLSS 2× 至 4×，或 FSR 2× |
| 存档与工具 | 共享存档管理、硬件监控，v1.4.0 至 v1.4.2 和 v1.3.1 支持故事模式修改器 | 共享存档管理、硬件监控、运行日志，v0.7.1 起可用故事模式修改器 |

### 可选引擎

顶部选择引擎，再到「安装与恢复」查看可用版本。可选包与启动器分开存放，按需下载。可将表中原名 ZIP 放在启动器旁的 `optional` 文件夹，点击「校验并部署」，也可用「使用本地完整包」选择文件。启动器核对包类型、大小和 SHA-256，跳过预发布、增量补丁和安装器。

各引擎请使用独立目录，避免共用同一路径或将一个引擎放进另一个引擎的子目录。切换引擎时游戏进度仍默认共享。

Vodka Continued 不同版本的 ZIP 文件同名。自动部署时，如果 `optional` 里的包和所选版本不匹配，启动器会保留原文件并在线获取所选版本。手动导入时遇到不匹配的包会停止，不会自动下载。TEQUILA 和 EMU-XBOX 的部署与修复仅使用校验通过的本地包。

| 引擎 | 首次部署的完整包 | 画面和操作 |
| --- | --- | --- |
| [Vodka Continued](https://git.gtahub.st/ClemEsBot1/vodka-continued/releases) | `vodka-continued-win64.zip`，1.1.5 约 38 MiB | 在「画面设置」选择 Legacy 或 Native，默认 Legacy。支持 F2 键位对照、按需编译和社区 2× 至 4×。 |
| [Vodka Reborn](https://github.com/leoH967/VodkaReborn/releases/tag/v1.1.0) | `vodka-reborn-win64.zip`，1.1.0 约 39 MiB | 暂停游戏后打开 Vodka Reborn 调整分支专属设置。支持 F2 键位对照、按需编译和社区插帧。 |
| [Anachronic](https://git.gtahub.st/LITH/anachronic/releases) | `Anachronic-1.0.4.zip`，约 17 MiB | 仅 GeForce RTX。手柄可按场景改键。首次需在上游工具准备本机运行文件。 |
| [Clancy](https://github.com/ka1qux/clancy-larp/releases) | `Clancy-3.1.14.zip`，约 49 MiB | 经典模式。输入和提示均选自动时可随设备切换。RTX 20 / 30 系社区插帧为实验选项，也可选择 FSR 2×。 |
| [LMB（Larp More Better）](https://github.com/larp-more-better/larp-more-better/releases/tag/v0.9.1) | `LarpMoreBetter-0.9.1.zip`，约 232 MiB | 使用 Native。首次需在上游窗口转换文件并准备纹理。可在 F10 中调整图形选项。 |
| TEQUILA | `TEQUILA-v3.2.1-portable-windows-x64.zip`，约 185 MiB | 原下载地址已失效。已有安装可继续使用，重装可导入对应的本地包。 |
| EMU-XBOX | `EMU-XBOX-v0.0.4-portable-windows-x64.zip`，约 186 MiB | 使用独立目录。RTX 20 / 30 系可用 FSR 2× 插帧配合 DLSS 超分。 |

**Vodka Continued**　选好渲染器，点「保存设置」或「保存并启动游戏」。切换后沿用同一份游戏进度和键位，Native 首次启动需要准备着色器。Native 需要 GeForce RTX 或 Radeon RX 9000 系列，其他显卡请用 Legacy。[1.1.5 发布说明](https://git.gtahub.st/ClemEsBot1/vodka-continued/releases/tag/vodka-continued-1.1.5) 提到 Native 长时间运行可能崩溃。使用 NVIDIA 621.47 驱动时如遇闪退，可先关闭插帧，再试 Legacy。

**Continued 和 Reborn 的离线组件**　两个分支独立安装，启动器按需从本地或上游获取并校验组件。可在 `optional` 内放置 `SDL3-3.4.20-win32-x64.zip`。RTX 20 / 30 系使用社区插帧时，Continued 需要 `MFGUnlocker-v1.8.1.zip`，Reborn 需要 `MFGUnlocker-v1.7.3.zip`。

**Anachronic 首次准备**　建议使用 Windows 11 24H2 或更新版本，并预留约 25 GB。选好游戏目录后，点「一键部署」和「打开首次准备」。在 Get Ready 查看并自行决定是否接受许可，点 Start 完成准备。退出上游窗口，再回到一键玩点「保存并启动游戏」，以使用共享存档和修改器。若提示缺少 FSR 或 MFG-Unlocker，在「管理准备文件」里的 Runtimes 安装对应组件。切换游戏目录或更新版本后可能需要再次准备。一键玩不会自动接受许可或清除上游生成的本机数据。

**Anachronic 准备配置损坏时**　点「打开首次准备」，确认恢复后原配置会以 `.invalid` 结尾保存在原目录。新配置只记录游戏路径，许可仍需在 Get Ready 中自行确认。更换显卡后校验同版本的完整安装会保留已生成的准备文件。

**LMB 首次准备**　[0.9.1](https://github.com/larp-more-better/larp-more-better/releases/tag/v0.9.1) 需要约 65 GB 可用空间。在「安装与恢复」中点「打开首次准备」，在上游窗口点 Choose Source Folder，选择与一键玩相同的游戏本体目录。保留默认输出目录，点 Prepare to Play，等待转换和纹理准备结束。关闭上游窗口，回到一键玩启动。启动器会校验游戏来源和转换结果。原来的 0.8.1 便携安装仍可使用。

**旧版引擎**　原 TEQUILA 和 EMU-XBOX 的发布地址现指向 [MERLIN](https://github.com/neon-agi/merlin/releases)。版本号与文件结构已改变。一键玩保留这两套旧版的本地验证、导入和启动功能，不会用 MERLIN 覆盖旧版。

上述引擎在 RTX 40 / 50 系上都只使用 NVIDIA 官方帧生成。启动器不会修改驱动配置。首次运行可能需要较长时间编译着色器。

分辨率列表随引擎切换。LMB 支持 5120×2160、3840×1600、2560×1080 等尺寸，TEQUILA 和 EMU-XBOX 支持 3840×1200，三者均可选择 5120×1440。旧配置中的尺寸不适用时，启动器会显示「沿用游戏设置」。VODKA 原版、Continued 和 Reborn 可选择原生超宽屏。Reborn 另提供 24 种固定分辨率。

Clancy、LMB、TEQUILA 和 EMU-XBOX 在部署及启动时按选项同步 LarpCity 的 `controls.ini`，不改原文件。关闭「跟随 LARP 键位」后可在游戏内独立改键。TEQUILA 和 EMU-XBOX 会优先使用各自数据目录的键位文件。若该文件不存在，启动器会沿用旧版运行目录中的键位，避免更新或修复时丢失 F10 改动。个别动作取决于引擎本身，F2 键位对照适用于 VODKA 原版、Continued、Reborn 和 Anachronic。

各引擎共用游戏本体、剧情进度、游戏语言和修改器。在一边保存并退出游戏，到顶部选择另一套引擎即可继续。VODKA 默认跟随 LARP 键位，也可切回独立键位。每个引擎各自保留画面设置和缓存，首次使用另一套引擎时会单独编译着色器。[LarpCity 发布页](https://git.larpcity.xyz/larpcity/larp/releases) · [VODKA 功能与硬件要求](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/README.md)

**使用 VODKA**　顶部选择「VODKA」，指定游戏本体目录和单独的 VODKA 目录，点「一键部署」。在「画面设置」调节预设、光追、插帧和帧率，再到「启动与监控 · 修改器」选择输入、语言和性能面板，点「保存并启动游戏」。[VODKA 官方稳定版](https://git.vodka.build/skuza/vodka/releases/latest)

**VODKA 社区插帧**　RTX 20 / 30 系选择社区 DLSS-G 2× 后，启动器自动传入倍率、超分和 Reflex，并跳过 [MFG Unlocker 首次菜单](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/launcher/src-tauri/src/process/runtimes.rs)。插件默认跟随游戏，无需另选倍率。退格键用于返回。插帧菜单默认用 **Insert**。启动器会保留不冲突的自定义键。若默认键或自定义键与修改器菜单、ViceHook 重载键或控制台键冲突，启动器会依次尝试 **Insert、Scroll Lock、Pause、End、Page Down**，选用第一个空闲键。[账号选择和加载画面可能暂时关闭插帧](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/crates/larp-gpu/src/dlssfg.rs)，进入剧情后可按 **F9** 查看统计。切到后台也可能暂停插帧。

从启动器 1.17.2 起，插帧列表按当前引擎和显卡显示可用倍率。[VODKA 0.9.2 最高支持 4×](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/crates/larp-gpu/src/dlssfg.rs)。启用插帧时，启动器会保留兼容的超分和 Reflex 设置，并隐藏冲突选项。关闭插帧后可以再次选择这些选项。旧版插件配置里有重复的菜单项时，启动器只修正 Windows 实际读取的第一项。

## 使用 LarpCity

1. 下载并运行启动器。Windows x64 单文件版自带 .NET 运行时、LarpCity 双平台正式版及 VODKA 正式版。游戏本体需单独准备。
2. 在「安装与恢复」选择游戏本体目录，里面应有 `game_scarlett_master.exe`。首次部署时，再为 LARP 组件选一个空目录。已有 LARP 的玩家可直接选择现有组件目录。
3. 首次使用点击「一键部署」。要离线安装，在「安装与恢复」点「部署内置 v1.4.0」。两种显卡版本都能直接用故事模式修改器。启动器自动识别 AMD 和 NVIDIA，也可手动指定。切换版本会保留进度和个人设置。每个官方包都按文件长度和 SHA-256 校验。[v1.4.0 稳定版](https://git.larpcity.xyz/larpcity/larp/releases/tag/v1.4.0)
4. 在「画面设置」选择显卡预设或手动调整。「启动与监控 · 修改器」中可以设置键鼠、手柄、游戏语言和监控面板。点击「保存并启动游戏」后生效。首次启动游戏时，LARP 可能需要编译着色器。

各引擎启动后，启动器会等待主窗口报告第一帧绘制。如果游戏提前退出，启动器会提示异常。等待约一分钟仍未检测到画面时，会显示进程仍在运行。点击「停止等待」或关闭启动器都不会结束已启动的游戏。各引擎各自的编译和退出记录可在「启动与监控 · 修改器」中点「打开运行日志」查看。

**有画面但按键没反应**　LARP 首次启动会先准备菜单，选择继续游戏后还可能追加一批场景管线。启动器分别提示菜单可接收输入和场景管线已就绪。两次都需要引擎确认，队列暂时归零时会继续等待。编译期间可以查看剩余数量、变化和启动耗时。若 45 秒没有新进度，启动器会提示查看日志。停在菜单等待操作时不会报超时。

**VODKA 无法启动**　先检查游戏本体目录和所选插帧模式。更换显卡后若缺少社区插帧组件，可改用 FSR 2×、关闭插帧，或联网补齐组件。点击「读取异常记录」可以查看与故障位置对应的建议。若首次在新目录启动时出现提示重试的异常，先确认游戏退出，在原目录重试一次并保留现有缓存。

**查看异常**　在「启动与监控 · 修改器」中点「读取异常记录」，可查看引擎记录的异常时间和错误码。如果引擎没有写出有效记录，启动器会检查最近 12 份启动日志，列出最近一次非零退出码和对应的日志文件名。单凭退出码无法确定故障原因。启动时若游戏在出画面前退出，启动器只附上时间和进程编号都符合本次启动的异常。

实测 VODKA v0.5.5 在新目录首启时可能出现特定的 0x80000003 异常。若界面提示在原目录重试，请确认游戏已退出，再直接点「保存并启动游戏」。测试中同路径重试成功，具体原因尚未确定。

## 检查和安装更新

主窗口的「检查更新」会同时检查启动器和当前引擎，两项结果分别显示。旧版 TEQUILA 和 EMU-XBOX 仅检查启动器更新。启动器从 GitHub Releases 获取更新，LARP 使用 [LarpCity 官方发布站](https://git.larpcity.xyz/larpcity/larp/releases)。启动器显示「上次核对」时，版本号来自该时间的本地记录。自动检查可复用 15 分钟内成功检查的结果，点击「检查更新」会立即联网。

VODKA 的[官方发布站](https://git.vodka.build/skuza/vodka/releases)和[官方下载站](https://download.vodka.build/latest/SHA256SUMS.txt)可能无法访问。「未能确认最新版本」表示本次没有取得可核验的官方版本。此时显示内置版本，已安装的版本仍可使用。首次部署或缺少厂商运行库时仍需联网。VODKA 检查最终返回 HTTP 403、404、410、429 或 451 时，当前会话暂停自动检查该引擎 15 分钟，仍可手动重试。遇到 HTTP 451 时直接停止请求。启动器和 LARP 的检查不受影响。

VODKA 发布接口恢复后，启动器会按正式版标签核对校验清单。接口不可用时可通过官方下载站的跳转地址识别正式版，下载和重试都固定到同一版本。安装前会根据该版本的 `SHA256SUMS.txt` 和文件大小校验 ZIP。

LARP 默认检查稳定版。需要测试版本时，在「安装与恢复」切到候选版通道。启动器按所选显卡匹配 Windows FULL 完整包，从同一版本的 SHA256SUMS.txt 读取对应文件的校验值。下载完成后会再次核对大小和 SHA-256。检查失败后，启动器会标明内置包或已通过校验的本地完整包。如果只有版本记录，直接安装按钮会停用。仍可在「安装与恢复」选择匹配的本地 ZIP。不会自动从候选版切回旧版。

- **启动器**　有新正式版时，点击「更新并重启启动器」。请先保存需要保留的设置。程序校验 Windows x64 EXE 的大小、SHA-256 和产品版本，原位替换并重新打开，保留原文件名。新版启动失败退出时会还原上一版。
- **LARP**　在「安装与恢复」选择显卡和稳定版通道，点击「一键更新」。从 v1.3.1 或 v1.4 候选版升至 v1.4.0 后，首次启动会重新编译着色器。启动器将旧缓存保留在还原点中。对手动解压的 v1.3.1，只移除路径和校验值均与已弃用的官方着色器一致的文件，回退时可还原。已安装的修改器、呼出键和存档都会保留。候选版只通过在线通道提供，使用候选版时会暂停加载修改器。已安装候选版的用户可点「切回稳定版」并确认。还原点来自本机的历史安装。
- **VODKA**　联网检查后可安装更新的正式版。检查失败或仍在等待时，可直接使用[内置 v0.9.2](https://git.vodka.build/skuza/vodka/releases/tag/v0.9.2)。可在「安装与恢复」选择与当前发布记录匹配的 ZIP，启动器会核对大小和 SHA-256。本机版本较新或同版本安装包校验值不同时，启动器保留现有版本。点击「校验并修复」会按安装清单核对文件，尽量复用已校验的运行库，缺失的组件由上游脚本联网补齐。
- **VODKA 0.9.2 来源**　原站不可用时，构建脚本可以从[已归档的发布记录](https://git.gtahub.st/github/git.vodka.build--skuza--vodka/releases/tag/v0.9.2)取得固定的 Windows 包。该包为 28,463,785 字节，SHA-256 为 `8661734d7297ecf32f295c882f81f193d0ed5b208aa2a840608133d46a92fb3c`。归档站不参与启动器在线更新检查。
- **VODKA 按需编译**　若启动等待时间很长，可在「安装与恢复 → 着色器与缓存」勾选「VODKA 按需编译图形管线」。引擎优先加载计算管线和之前用过的图形管线，首次到达新场景时可能卡顿。默认关闭，其他引擎不受影响。
- **LMB 按需编译**　在同一位置可单独勾选「LMB 按需编译图形管线」。该选项使用 LMB 的 `LARP_PREWARM_TIER=off`，缩短启动等待，但遇到新场景时可能卡顿。取消勾选后，下次启动恢复上游默认预编译。TEQUILA 和 EMU-XBOX 不提供这个开关。
- **VODKA 缓存与回退**　从 v0.7.2 到 [v0.7.6](https://git.vodka.build/skuza/vodka/releases/tag/v0.7.6) 可复用兼容缓存。[v0.7.7](https://git.vodka.build/skuza/vodka/releases/tag/v0.7.7) 调整了缓存格式，跨过该版本时要重新编译一次。从 v0.7.7 升至 [v0.8.0](https://git.vodka.build/skuza/vodka/releases/tag/v0.8.0) 或 [v0.8.1](https://git.vodka.build/skuza/vodka/releases/tag/v0.8.1) 可复用兼容部分，v0.8.0 升至 v0.8.1 也可复用。从 v0.8.1 升至 [v0.9.0](https://git.vodka.build/skuza/vodka/releases/tag/v0.9.0) 时可沿用已验证的缓存。根据 [v0.9.1 发布说明](https://git.vodka.build/skuza/vodka/releases/tag/v0.9.1)，从 v0.9.0 升级也可以保留缓存，首次启动只需补编发生变化的部分。v0.9.1 升至 [v0.9.2](https://git.vodka.build/skuza/vodka/releases/tag/v0.9.2) 时也会保留同一缓存目录。启动器会核对新旧版本号及官方 ZIP 的 SHA-256，无法确认兼容时使用独立缓存。更新保留上一版，回退前会重新校验文件。自动清理会跳过当前版和回退版，只处理已登记的旧缓存中可识别的文件，也可以先预览再清理。

VODKA、Continued 等引擎回退后再更新到原版本时，启动器会先检查上次保留的运行文件。版本、包校验值、显卡配置和文件清单都匹配时，可直接切回并继续使用原缓存。

下载启动器或引擎发布包时，连接中断后会在本次操作内自动重试。服务器支持续传时会从中断位置继续。写入目标文件前会核对完整长度与 SHA-256。

## 画面、操作与语言

LARP 自 v1.4-rc.3 起支持 1280×800、1920×1200、2560×1600、2880×1800 四档 16∶10 分辨率。切回旧版时，启动器会隐藏不支持的选项。

「画面设置」集中管理显卡预设、分辨率、超分、插帧、基础帧率和主机画面配置。展开「光追与画面细节」可调太阳和局部光追阴影、光追加速结构、动态与远处阴影、全局光照、反射、体积、纹理及流送预算。光追、光照、反射和体积为 LARP 实验项。[上游画面设置](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-game/src/settings.rs)

| 显卡预设 | 输出 / 超分 | 主机配置 | 光追阴影 / 纹理 | 典型显卡 |
| --- | --- | --- | --- | --- |
| 轻量 | 1080p / 平衡 | Series S | 低，纹理降两级，流送 1500 MiB | RTX 3050 6 GB、RX 6500 XT |
| 均衡 | 1080p / 质量 | Series S | 低，纹理降一级，流送 2500 MiB | RTX 3060、RX 6600 XT |
| 清晰 | 1440p / 质量 | Series S | 中，动态光追阴影开启，完整纹理 | RTX 2080 Ti、RTX 4070、RX 6700 XT |
| 高画质 | 4K / 质量 | Series X | 高，动态和远处光追阴影开启，完整纹理 | RTX 4080、RX 7900 XTX、RX 9070 XT |

启动器按目标显卡的型号和 DXGI 报告的专用显存推荐档位。显存较少或使用移动显卡时，推荐值会更保守。RTX 使用 DLSS 超分，Radeon 使用 FSR。前三档默认关闭插帧。4K 档在符合条件的显卡上使用 2× 插帧。RTX 40/50 系开启插帧时固定使用 NVIDIA 官方 NGX，其他受支持显卡的 4K 预设使用 FSR。实际帧率随场景和硬件变化。[上游显存配置参考](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/docs/setup-and-quickstart.md)

RTX 40 系可选官方 DLSS 2×，RTX 50 系可请求官方 2× 至 6×。LARP 会按本机驱动报告的能力限制实际倍率。从 RTX 20/30 系换卡后，启动器会将已启用的社区插帧切到官方后端，并按新卡调整倍率。原先关闭插帧的配置继续关闭。[NVIDIA DLSS 硬件支持](https://www.nvidia.com/en-us/geforce/technologies/dlss/) · [LARP 原生倍率限制](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-gpu/src/dlssfg.rs)

已有安装打开时读取当前设置。选档或点击「套用本机推荐」会填入可编辑的画面选项，保留已有基础帧率上限，点击「保存设置」或「保存并启动游戏」后写入。手调画质后会显示「自定义」。全新安装会预选本机推荐，轻量档首次以 30 FPS 起步，其余档为 60 FPS。

在游戏里按 F10 修改画面设置后，切回启动器时会重新读取已写入磁盘的选项。启动器里尚未保存的改动会保留。两边改了同一项时，点击保存会采用启动器中的选择。所选分辨率与主屏比例不符时，界面会提示黑边可能出现在哪一侧。

### RTX 20 / 30 系社区 DLSS 帧生成（启动器 1.10.0 起）

在「画面设置 → 插帧」选择「社区 DLSS-G 2×」，再点「保存并启动游戏」。需要 Windows 硬件加速 GPU 计划、NVIDIA R580 或更新驱动、支持 Streamline 的 NVIDIA 版 LARP，以及已启用的 DLSS 或 FSR 超分。完整启动器内置 DLSSG for SM86 0.4.3-bugfix2 和 NVIDIA Streamline 2.14.16，首次启用可离线部署。选择「关闭」或「FSR 2×」后，社区组件在下次启动时停用。[社区组件](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.3-bugfix2) · [NVIDIA Streamline](https://github.com/NVIDIAGameWorks/Streamline/releases/tag/v2.14.16) · [LARP 接入说明](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/docs/setup-and-quickstart.md#6-mfg-unlocker-and-streamline-dlss-frame-generation)

2× 在相邻基础帧之间请求生成一帧，3× 到 6× 分别请求生成两到五帧，在菜单中标为实验选项。生成额外帧也会占用 GPU，实际显示帧率还受场景和显示器刷新率影响。使用键鼠可以先试 2×。LARP 在使用 Streamline 插帧时会启用 Reflex。运行日志会记录接受或拒绝的倍率、回退、显存警告和初始化失败。[LARP 帧生成实现](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-gpu/src/slfg.rs) · [LARP Reflex 实现](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-gpu/src/reflex.rs)

RTX 2080 Ti 在约 60 Hz 主屏上的一次逐档实测中，游戏输出 1080p，使用 DLSS 质量和同一室内剧情存档。PresentMon 记录的 4 秒稳定段平均送屏帧率为关闭 22 FPS、FSR 2× 35 FPS、社区 DLSS-G 2× 45 FPS、3× 56 FPS、4× 到 6× 约 59 FPS。社区各档日志分别记录到每个基础帧生成 1 至 5 帧。切入游戏时的短暂停顿计入发布记录的整段平均值。[逐档数据与测试条件](https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/tag/v1.10.2)

| 设置 | 可调整的内容 |
| --- | --- |
| 画面 | 输出分辨率、DLSS 或 FSR 超分辨率、画质档位、插帧、基础帧率上限、锐化、Reflex 和动态模糊。可用的插帧选项取决于显卡。 |
| 操作 | 键鼠模式启用直接鼠标视角与键盘按键提示，也可切换到手柄。 |
| 故事模式修改器 | 在游戏内打开中文菜单，使用角色整备、车辆救援、传送、时间天气和通缉等功能。启动器可更改菜单呼出键。 |
| 游戏语言 | 简体中文、繁體中文和 English。更改会在下次启动时应用到游戏菜单和剧情字幕。已有游戏语言配置会在切换前备份到 LARP 目录下的 `backups`。旧版语言存档会保留同一槽位中的其他设置。 |

**启动车辆的双摇杆提示**　在提示两个摇杆向内的点火步骤，鼠标保持静止，同时按住 **D + J**。D 对应左摇杆向右，改过「向右移动」时用自己的绑定键。右摇杆向上、向左、向下、向右分别用 **I、J、K、L**。按下右摇杆是另一项操作，默认用 C。部分场景仍使用手柄图标。[LARP 键鼠输入实现](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-hle/src/modules/gameinput/mouse.rs)

### LARP 默认键鼠对照

这张表列出 LARP 的默认操作，对应启动器随附的 `keyboard-default.ini` 和游戏内的 Default 手柄布局。在 F10 经典面板的 Controls 页，蓝色一列显示当前生效的键位。选中一项后，下方的 Classic PC preset 显示在 F10 重置到经典预设后会用的键。部分键帽在启动时生成。改键后请重启游戏，切换设备时可由引擎自动更新提示。步行、驾驶和飞行可能复用同一个手柄图标，具体动作看当前场景。

| 场景 | 默认操作 |
| --- | --- |
| 步行 | WASD 移动，Shift 冲刺，按住 G 慢走，空格跳跃或攀爬，Ctrl 蹲下。 |
| 战斗与互动 | 左键射击，右键瞄准，X / Z 分别是这两个动作的键盘备选。鼠标中键或 B 近战，Q 掩体，按住 Tab 打开武器轮盘。F 或 E 上下车或执行画面中的 Y 互动。 |
| 视角与菜单 | C 回头，Caps Lock 同时按下两根摇杆。Enter 确认，Backspace 返回，Esc 或 P 暂停，M 或 V 对应手柄 View。方向键导航，T 打开手机。 |
| 普通驾驶 | W 油门，S 刹车或倒车，A / D 转向，空格手刹，G 喇叭，H 车灯，Q 载具菜单或电台。启用键盘驾驶时，Shift / Ctrl 控制前后倾斜。 |
| 吊车臂（MOVE ARM） | 在驾驶位分别按住 Shift 或 Ctrl。v1.3.1 的键帽可能只显示步行用的 W/S。也可按住主键盘 5 或鼠标侧键 4 上下拖动。 |
| 双摇杆解谜 | I 上、J 左、K 下、L 右。需要用鼠标拖动时，鼠标侧键 4 或主键盘 5 控制左摇杆，侧键 5 或主键盘 6 控制右摇杆。双摇杆同时向内的默认组合是 D + J。 |
| 飞机或直升机驾驶席 | Shift / Ctrl 增减推力，W / S 压低或抬高机头，A / D 横滚，Q / E 偏航，空格开火，G 收放起落架。打开 Num Lock 后，小键盘加减号可调推力，8 / 5 调俯仰，4 / 6 横滚，7 / 9 偏航，0 开火。 |

Radeon 版优先使用 FSR，可选 FSR 2× 插帧。已有配置中的 DLSS 会在保存时转换成 FSR。要更换已安装的显卡版，到「安装与恢复」选好平台后点「切换显卡版」。原版的运行文件和着色器缓存会进入还原点，游戏进度保存在原目录。

启动器默认在成功更新、校验修复或还原 LARP 后清理旧版缓存。「安装与恢复 → 旧版缓存」可关闭自动清理，或先查看可以清理的文件数量和大小，再决定是否立即清理。当前版本和最近一份可回退的缓存会完整保留。清理范围仅限有还原记录的旧目录中格式可识别的着色器、图形管线和 DirectStorage 缓存。更早的版本仍可还原，首次启动时可能需要重新编译。游戏运行或安装待恢复时暂停清理，存档、还原文件、修改器、自定义文件和系统显卡缓存均保留。

**基础帧率上限**控制插帧前的渲染目标。可选 30、40、60 FPS 或常见高刷档，如 90、120、144、165、240 和 360 FPS，也可直接输入 61–1000 的整数。点击「保存并启动游戏」后生效。实际帧率取决于场景与硬件。LARP v1.4.0 的 NVIDIA 和 AMD 版都原生支持高帧率。启动器将高帧率目标保存在安装目录的 `.larp-manager/frame-rate.ini` 中，原版 `.cmd` 仍可用 60 FPS 启动。[LARP 帧时钟](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-gpu/src/frame.rs)

**主机画面配置**决定游戏使用哪台 Xbox 的图形和内存预设。手选输出分辨率优先，两种配置都可以单独设置帧率。手动流送预算作为上限使用，游戏会取它与主机预算中较低的值。[上游画面说明](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/docs/faq.md) · [上游配置指南](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/docs/setup-and-quickstart.md)

| 主机画面配置 | 默认输出 | 默认纹理和几何流送预算 | 如何选择 |
| --- | --- | ---: | --- |
| Xbox Series S | 1920 × 1080 | 3977 MiB | 显存压力较低，6–12 GB 显卡可优先选 S。 |
| Xbox Series X | 3840 × 2160 | 6236 MiB | 可驻留更多场景细节，16 GB 及以上显卡可优先试 X。 |

## 启动与监控 · 修改器

### 步行与奔跑、辅助瞄准

LARP 和 VODKA 共用以下游戏设置。点「保存设置」或「保存并启动游戏」时，启动器会同步选中的值。已经一致时不会创建新的设置版本。

- **步行与奔跑** 控制普通移动速度，默认「普通跑步 · Run」，对应游戏内的 `Settings → Gameplay → Movement → Movement Speed`。战斗移动速度保持原值。
- **手柄冲刺方式** 在「启动与监控 · 修改器」中单独选择，各引擎共用，保存后下次启动游戏生效。切换时保留普通移动速度、辅助瞄准和键盘绑定。1.18.17 已选「手柄推满冲刺」的用户会保留推满模式。
  - **按下左摇杆（LS / L3）** 是默认选项。移动时按下左摇杆冲刺，无需修改器。在「普通跑步」下只推满摇杆就是普通跑步。
  - **推满左摇杆（自动冲刺）** 需要启用故事模式修改器和一键玩快捷工具。徒步时推到约八成并保持约 0.12 秒即可触发一次冲刺，回中再推可以再次触发。手动按下仍然有效。驾驶、瞄准、游泳、蹲伏和打开修改器菜单时不会自动触发。游戏继续管理耐力和场景限制。引擎不兼容、修改器停用或快捷工具读不到手柄时，仍需手动按下摇杆。
- **辅助瞄准** 默认选「自动锁定 · Lock-On」，辅助强度为 4。也可选部分辅助或自由瞄准。手柄和键鼠使用同一份游戏设置，直接鼠标视角的实际辅助效果取决于引擎。
- 想长期使用游戏菜单里的自定义值，请将相应选项改为「保留游戏内设置」。这会停止同步该项，保留游戏当前值。辅助瞄准选择「保留游戏内设置」或「自由瞄准」时，启动器也会保留原有辅助强度。
- **故事模式增强瞄准** 在「启动与监控 · 修改器」里启用故事模式修改器后设置。两项均可单独选择「关闭」「核心躯干（胸部）」或「头部」，新安装默认关闭。各引擎共用，保存并重新进入游戏后生效。两项都需要自己开火。
  - **准星跟随** 需要启用一键玩快捷工具。徒步持枪时，按住 LT 或鼠标右键，先将准星移到正在与你交战的敌人附近。游戏识别目标后，视角会向所选部位移动。切换游戏锁定目标时，跟随会重新检查新目标。松开瞄准、目标被遮挡或超出跟随范围时停止。大幅手动转向可接管视角，松开瞄准再按可重新跟随。
  - 遇到较长卡顿时，快捷工具会放弃上次跟随的目标，等游戏重新识别后再继续。准星接近所选部位时会减少细小的反向调整。跟随无法消除游戏本身的渲染卡顿。
- **射击修正** 使用 Kerosene 的「辅助瞄准」，不移动视角。选择部位会设置子弹模式、仅敌对目标和视线检测。你开枪时，修改器会向瞄准圈内选中的敌人额外发射一颗修正弹。落点按身高估算，敌人蹲下或坐着时可能偏高。修正弹未造成伤害时，修改器可能直接扣除目标生命值。头部档的修正伤害为胸部档的两倍。可按 Home（默认）进入「武器 → 辅助瞄准」调整范围等选项。若已关闭「记住选项」，请在游戏内设置。
  - 想自己控制视角，可以只开射击修正。两项同时使用时建议选同一部位。多人交战时，准星跟随的敌人和修正命中的敌人可能不同。
- **手柄体感**　当前正式版暂停体感瞄准和手柄传感器检测。旧版开启过体感也无需手动关闭，升级后仍可使用摇杆、扳机和游戏内辅助瞄准。

### 键位与监控

**游戏按键提示**　在「启动与监控 · 修改器」选择「游戏按键提示」，保存后下次启动生效。各引擎共用提示样式，各自保留操作方式。

- **游戏中切换**　「操作方式」选择「自动识别键鼠和手柄」或「键鼠 · 直接鼠标视角」，提示选择「自动跟随输入」。按手柄键或推摇杆切到手柄，松开按键、摇杆和扳机后，再按键盘或移动鼠标切回来。两种操作方式都支持在游戏中切换。VODKA 使用[官方的手柄隐藏指针选项](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/README.md)，移动鼠标、打开设置或按 F6 释放鼠标即可恢复指针。
- 如果曾在 F10 中关闭键鼠，选好上述任一操作方式，点击「保存设置」或「保存并启动游戏」即可重新启用。LARP 只修正当前生效的键位文件中关闭键鼠的开关，保留自定义按键。VODKA 选择跟随 LARP 时，独立键位文件保持不变。
- 如果误触鼠标后提示频繁切换，选择「Xbox」或「PlayStation」可固定对应图标，仍能使用键鼠。「键盘和鼠标」固定显示键帽。
- 「仅手柄」默认显示 Xbox 图标，也可以选 PlayStation。VODKA 暂停键位同步。要恢复游戏内切换，请退出游戏，在启动器改回上述任一操作方式，再保存并启动。

**VODKA 键位**　默认勾选「跟随 LARP 键位」。展开「查看下次启动的键位对照」可核对实际映射和点火组合。它只读取配置。F10 修改后，收起再展开即可重新读取。按 **F6** 可锁定或释放鼠标。

从启动器进入 VODKA 后，按 **F2** 显示键位对照，再按一次收起。面板不会暂停游戏，切出游戏会自动收起。每次打开都会重读本次游戏使用的键位文件，包括在 F10 里保存的独立键位。无需开启硬件监控。可在启动器取消勾选「游戏内键位对照（F2）」。仅手柄模式或游戏键位已占用 F2 时，面板不会弹出。

**先看场景，再看右栏。** F2 中间一栏按 VODKA 启动时的绑定列出常见键鼠图标，右栏显示当前按键。`/` 表示任选其一，`+` 表示同时按下。游戏内用 F10 改键后，部分[图标会沿用启动时的按键](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/crates/larp-game/src/prompts.rs)。重新打开 F2 即可核对新键位。跟随模式下若要长期保留改动，请在 LARP 中改键。

原版[右摇杆方向显示为鼠标箭头](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/crates/larp-hle/src/modules/gameinput/mnk.rs)，默认点火看到 `D + M←` 可按 `D + J`。同一个 `WS` 图标代表左摇杆上下，[驾驶和飞行的实际操作不同](https://git.vodka.build/skuza/vodka/src/tag/v0.9.2/crates/larp-hle/src/modules/gameinput/mnk.rs)。下表为跟随启动器默认键位的情况。

| 场景 | 默认键位 |
| --- | --- |
| 上下车、点火 | F 或 E 上下车。点火时保持鼠标静止，同时按住 D + J |
| 普通驾驶 | W 或 X 加速，S 或 Z 刹车，A / D 转向，空格手刹，G 鸣笛，H 车灯。F5 临时切到步行键位，再按一次恢复驾驶 |
| 吊臂、左摇杆上下 | 普通驾驶时用 Shift / Ctrl。按住 Alt 再按 W 或 S 可临时切回摇杆。部分剧情小游戏会直接使用 W / S |
| 载具菜单和互动 | 在 VODKA 中按住 ← 或 3 打开车载菜单。开车时 Q 对应 RB，飞行时 Q 用于偏航。↑ 对应车内互动，→ 或 4 对应同伴菜单。右摇杆上、左、下、右对应 I、J、K、L |
| 车内和船只 | 普通驾驶时用退格低头（手柄 B），X 对应键盘 B 或鼠标中键。船只跳跃用 X 对应的键。菜单中优先用键盘 B |
| 快速导航 | 按住 ↓ 再按 B 切换镜头 |
| 飞行驾驶席 | W / S 控制推力，小键盘 8 / 5 控制俯仰，A / D 横滚，Q / E 偏航。G 和 Shift 都会按下左摇杆，请用 W 增加推力，以免误收放起落架。E 用于偏航时，Y 只用 F。小键盘 0 是 RB 的备用键，步行时也有效。使用小键盘时开启 Num Lock |
| 游泳和跳伞 | 默认手柄布局下，游泳用 Shift 加速、空格上浮、Q 下潜。跳伞时空格开伞、F 脱伞 |

- **两边用同一套键**　在 LARP 的 **F10 → Controls** 里改键并保存。启动器会在部署、更新、修复、回退 VODKA、保存设置和每次启动 VODKA 时按 LARP 的顺序查找 `controls.ini`，先查安装根目录，再查 `data/7952987A` 和 `bin`。三处都没有文件时使用启动器的默认键位。在外部更新 VODKA 后，下次从本启动器启动也会重新核对。直接运行 `vodka.exe` 不会触发同步。
- **默认步行操作**　WASD 移动，Shift 冲刺，空格跳跃，Ctrl 蹲下，F 或 E 互动，T 打开手机。
- **引擎差异**　VODKA 0.9.2 无法完整复现按住 G 慢走、鼠标拖动双摇杆和 Q 随载具切换功能。只支持单键的操作采用第一个有效按键。两边的鼠标灵敏度单独保留。
- **单独改 VODKA**　取消勾选并保存，再进入 VODKA 的 **F10 → Key bindings**（旧版为 **Controls**）改键。跟随模式单独使用 `Vodka/data/oneclick-larp-bindings.ini`，保留原有的 `Vodka/data/bindings.ini`。跟随时在 VODKA 内修改或重置的共用按键，下次启动会按 LARP 的配置重新设置。

首次使用 VODKA 会沿用已保存的操作和监控偏好。之后可分别保存。切回启动器后，未手动改动的画面选项会同步读取 F10 的保存结果。

紧凑硬件面板默认贴在游戏画面右侧中段，为顶部导航、通缉星和现金留出空间。在「启动与监控 · 修改器」的「硬件面板位置」可以切换到左侧中段，下次启动游戏时生效。游戏帧率和帧时间取自当前引擎的游戏窗口。NVIDIA 显卡通过 NVML 读取，Radeon 通过 AMD 驱动自带的 ADLX 读取。监控按驱动实际提供的传感器显示功耗、温度、利用率和显存，Radeon 的整卡与芯片功耗分别标注。若 MSI Afterburner 正在提供 CPU 功耗，面板也会显示该读数。可点「读取当前硬件数据」预览。[AMD ADLX](https://gpuopen.com/adlx/)

小窗口下硬件面板会自动缩小，较长的显卡名称会换行显示。紧凑面板显示游戏渲染的基础帧率。选择「详细帧率（含插帧）+ 硬件」或在游戏中按 F9，可查看游戏的插帧统计。Streamline 模式下，面板依据基础帧率和运行库报告的倍率计算数值。要测显示器实际收到的帧数，可用 PresentMon 的显示时间记录。也可以在启动器选择「仅精简帧率」或「关闭自动显示」。[上游帧率统计](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/crates/larp-gpu/src/overlay/perf.rs) · [PresentMon 指标定义](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md)

### 故事模式修改器

LarpCity v1.4.0 至 v1.4.2 和 v1.3.1（NVIDIA 和 AMD）、VODKA v0.9.2、Vodka Continued、Vodka Reborn、Anachronic、Clancy、LMB、TEQUILA 与 EMU-XBOX 共用修改器、启用状态、快捷工具和菜单呼出键。选好引擎后，在「启动与监控 · 修改器」中点「修改器设置」。已有用户保持原来的启用状态即可。只装 VODKA 也能使用。

各引擎均使用原生插件加载功能。VODKA、Continued、Reborn 和 Anachronic 直接读取共享插件目录。Clancy、LMB、TEQUILA 和 EMU-XBOX 在运行期间临时连接共享插件目录。LARP 启动前会检查官方程序的 SHA-256，随后临时连接空闲的 `bin\mods` 或 `mods` 路径。退出后 Windows 自动移除本次连接。已有目录、存档和修改器设置都会保留。检测到重复的插件、其他加载器或两个路径都被占用时，启动器会提示处理冲突或停用修改器。[LARP 插件目录说明](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.4.0/apps/larp/src/mods.rs#L441-L455)

在「启动与监控 · 修改器 → 故事模式修改器」点「安装并启用」。启动器内置 [Kerosene 0.15.0-alpha](https://github.com/ACDevkit/Kerosene/releases/tag/v0.15.0-alpha) 和 ViceHook 0.33.0，安装前核对 SHA-256。已启用且文件完整的 0.10.1-alpha 和 0.14.5-alpha 会在下次启动游戏时离线升级，也可点「更新修改器」。已停用的修改器更新后仍保持停用。

进入故事模式后按 **Home** 打开或收起菜单。方向键选择，**Enter** 确认，**Backspace** 返回。Xbox 手柄默认同时按 **RB + 十字键左**，两个键的按下时间相差不能超过 **150 毫秒**。用十字键选择，**A** 确认，**B** 返回。若已在修改器中改为单键，按提示的一个键即可，双键时间限制只对组合键生效。若曾关闭修改器手柄输入，可在退出游戏后点「恢复修改器手柄输入」，原组合键会保留。呼出键以启动器显示为准，退出游戏后可点「应用呼出键」更改。如果修改器关闭了手柄输入，推满左摇杆自动冲刺也会暂停。

**自动分配的菜单键**　Clancy 和 EMU-XBOX 优先使用 F7，若该键已被占用，会尝试 F5 等备用键。其他引擎通常优先使用 F4。和引擎操作冲突时，可以改用 Home。切换引擎或 Continued 渲染器时，启动器会根据实际运行的程序重新显示呼出键。

**F2 键位对照**　VODKA 原版、Continued Legacy 和 Reborn 开启对照时，会让自动分配的按键避开 F2。手动绑定的 F2 会保留，并显示冲突提示。Continued Native 和 Anachronic 由修改器自行保留 F2，启动器不会为对照改写这两种模式的快捷键。使用社区插帧时，启动器还会检查插帧菜单和修改器是否用了同一个呼出键，保留没有冲突的自定义键。

游戏里打开 **扩展 → 一键玩快捷工具**。已启用旧版修改器的用户用新版启动器启动一次游戏即可离线补齐此页。

游戏黑屏加载或切换角色时，快捷工具会提示等待。画面恢复并能控制角色后可再次使用。

| 快捷工具 | 实际效果 |
| --- | --- |
| 武器库存 | 选择武器后点「检查武器库存」。提示会区分随身携带、已拥有和仅有库存记录。若库存暂时无法确认，请稍后重试。 |
| 刷车 | 用左右键选择车型，再选「生成所选载具」按 Enter。可选 Banshee、Tempesta、Dominator、Sultan、Bison 和 Carbon RS。优先在角色前方约八米生成，最多检查周围 12 个位置，跳过被占用、水下或地面高度无法确认的位置。玩家保留原来的座位。 |
| 出行整备 | 恢复角色生命、耐力及该角色当前可用的体能状态，乘车时一并检修和清洗当前载具。 |
| 清除当前通缉 | 一次清除当前星级，之后仍会按游戏规则重新触发。 |
| 检修并清洗座驾 / 停车并扶正座驾 | 检修后会复查引擎、车身、油箱和轮胎。若游戏尚未确认修复，会提示停车检查。扶正时会停住载具并保留朝向。下车后使用会提示先进入载具。 |
| 四档时间与还原 | 切到 07:00、12:00、19:00 或 00:00。同次游玩中可还原到首次调整前的时、分、秒。 |

**领取武器**　打开修改器主菜单的 **收藏夹 → 武器**。首次安装或从 0.10.1-alpha 升级时，若收藏夹为空，启动器会添加 Girardi ES18、Klose K17、Girardi AZ1200、Vom Feuer VF5、Kozlov KZ-59 和 Fairview FF-50。已有收藏会保留，修复时也不会重新添加手动移除的条目。启动器会显示常用武器的收藏数量。退出游戏后可点「补齐常用武器收藏」，只追加缺少的条目，不改动原有顺序和名称。收藏后仍需在游戏内领取。所有武器均可从 **武器 → 发放武器** 中选择。

**同类枪位已满时，领取新枪可能替换原枪。** 想保留原枪，请先手动腾出枪位。新版 Kerosene [发布包不提供开发命令](https://github.com/ACDevkit/Kerosene/blob/v0.15.0-alpha/src/lab.cpp#L6-L10)，因此由修改器原生菜单发放武器。完整车型目录仍在主菜单的「生成载具」。

主菜单还提供 **玩家 → 无敌模式 / 现金与银行 / 通缉等级**、**武器 → 弹药 → 无限弹药 / 无需换弹**，以及生成载具、传送与书签、天气、保镖与衣柜。[Kerosene 菜单说明](https://kerosene.gg/docs/)

钱包、储藏现金和 BuckMe 银行余额分别记录。在没有可写银行资金记录的存档中，增加银行余额可能会显示「请给钱包加钱」。给钱包加钱只会改变钱包余额。可重新打开「现金与银行」核对各项金额。

若只想消除眼前的星级，可用快捷工具「清除当前通缉」。原版主菜单的「永不通缉」会持续将通缉上限设为零。若开启前上限是六星，关闭后上限会回到五星。

在启动器点「停用修改器」后，下次启动游戏时生效。若在游戏里单独关闭过快捷工具，可在「扩展 → 扩展设置」重新启用。切回启动器时，呼出键与扩展状态会重新读取。

若切换准星、雷达后发现修改器重启时语言或自定义按键丢失，使用新版启动器启动一次已启用修改器的游戏，即可修复这类配置首行损坏，并保护后续的设置。

安装后保留已校验的原版安装包，缺失时可从启动器内置包离线修复。快捷工具也能单独离线升级或修复。更新时同步未修改的旧版中文词条和默认列表。修复会补回缺少的资源，并保留自定义热键、收藏、载具清单、主题和翻译。替换损坏的已安装快捷工具前，原文件会备份到 `.larp-manager/kerosene/backups`。

快捷工具为本项目的开源 Kerosene 扩展。开发者可用 Windows x64 MinGW-w64 对上游 v0.15.0-alpha 源码运行 `./trainer/Build.ps1 -KeroseneSource <源码目录> -Test`，构建扩展并执行动作测试。[源码](trainer/quick-tools.cpp) · [第三方许可](trainer/NOTICE.txt)

## 存档管理

选任一引擎，打开「存档管理」即可查看相同的剧情槽位、玩家资料和游戏语言配置。共享存档位于所选 LarpCity 目录的 `data/7952987A/saves` 下。只安装 VODKA 时也会使用这个位置，以后安装 LarpCity 就能直接继续。游戏运行时可以刷新列表。导入、导出或用另一引擎开始游玩前，请先正常退出当前游戏。

首次连接会合并已有槽位。同名且内容不同的槽位都通过校验时，采用保存时间较晚的一份，时间相同则沿用 LarpCity 的版本。如果 LarpCity 的同名存档内容校验失败，优先使用通过校验的 VODKA 存档。打开「自动备份」可以找到另一份的 ZIP。校验失败的原件会单独打包，避免影响其他槽位的恢复。原来的 VODKA 存档目录还会保存在 VODKA 的 `backups/shared-saves` 下。连接完成后，各引擎直接读写同一份原生存档。VODKA 需要位于支持 Windows 目录联接的本机磁盘，例如 NTFS。

迁移磁盘后如果共享目录联接丢失，启动器会从上次登记的位置找回原存档。发现原存档目录不可用时会暂停连接。请先接回原磁盘或恢复该目录，再重试。

### 启动前备份与恢复

默认开启「启动游戏前自动备份」。使用任一引擎点击「保存并启动游戏」时，会在游戏启动前检查共享存档，内容变更后生成一份带校验的 ZIP。各引擎共用最近 5 份，保存在 LARP 目录的 `backups/saves/play`。备份失败会询问是否跳过本次备份，默认取消启动。

- **刚退出游戏就要备份**　点「立即备份」。即使关闭自动备份也能使用。没有存档或与最近一份内容一致时会跳过。关闭开关不会删除历史备份。
- **删除进度备份**　退出游戏，在「存档管理 → 进度备份」选择时间，点「删除备份…」。可以逐份勾选、全选，或点「只选旧备份」保留最新一份。核对数量和大小后点「永久删除」。删除不会经过回收站。当前游戏进度、手动导出的 ZIP、导入和合并前的备份会保留。若仍开启自动备份，清空后下次启动会重新备份。
- **找回之前的进度**　在「存档管理」按时间选择备份，点「预览与恢复」。默认只勾选剧情槽位。可再勾选玩家资料或游戏语言，确认后才写入。恢复前另存同名槽位，预览后若本机存档有变化会停止恢复。
- **修复不完整的槽位**　当某个槽位缺少数据文件或清单损坏，且界面提示可以修复时，选择含同名槽位的完整备份。每次只修复一个槽位，原文件保留在原处，恢复的进度作为新版本写入。各引擎都能读取恢复后的进度。
- **长期保留进度**　用「导出全部」另存到其他位置。手动导出遇到已登记的备份文件名时，启动器会提示另选文件名。手动导出、首次合并和导入前的备份不计入上述 5 份。轮换只清理登记过且内容仍与校验值一致的普通文件。索引不可读时，可从「打开自动备份」的 `play` 文件夹手动选择 ZIP 导入。

### 导入、导出与迁移

- **备份进度**　选中剧情槽位后点「导出所选存档」。要迁移到另一台电脑，点「导出全部」，把生成的 ZIP 复制到新电脑即可。
- **恢复存档**　点「导入存档包」选择启动器生成的 ZIP，核对导入时间和本机时间，再勾选要恢复的条目。只想换剧情进度时，单选剧情槽位即可。新安装可以直接导入第一份存档。
- **导入原生存档**　点「导入原生文件夹」选择备份里的 `saves` 文件夹、游戏配置文件夹或单个槽位。单个 `v数字` 版本目录也可导入。普通 ZIP 压缩的原生文件夹可先解压。
- **找回覆盖前的进度**　每次导入前，已有的同名槽位会自动备份到当前 LARP 目录的 `backups/saves`。点「打开自动备份」即可找到对应 ZIP，再用「导入存档包」恢复。

启动器会核对存档包的游戏标识、文件清单和 SHA-256，并验证已识别的游戏存档校验值。游戏保留多个版本时，列表读取最新的完整版本。[LARP 存档格式](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.2.4/crates/larp-hle/src/modules/xgamesave.rs)

## 从源码构建

在 Windows 上安装 .NET 8 SDK 后，用 PowerShell 7 运行下列命令。准备脚本校验两份 LARP 正式版 ZIP、VODKA 便携包、Kerosene 修改器包及 DLSSG for SM86 与 Streamline 两个组件包。用 `-SourceDirectory` 指定含这六个文件的本地目录可离线构建。VODKA 包可使用上游文件名 `vodka-win64.zip`。修改器包使用 `Kerosene-0.15.0-alpha-larp.zip`。两份 LARP ZIP 的相同数据只存一次，部署时还原原始 ZIP 并重新校验。[LARP](bundles/stable.json) · [VODKA](bundles/vodka.json) · [修改器](bundles/kerosene.json) · [插帧组件](bundles/community-dlssg.props)

```powershell
.\bundles\Prepare.ps1
dotnet publish .\LarpManager.csproj -c Release -r win-x64 --self-contained true -o .\artifacts\publish
```

生成的单文件程序位于 `artifacts\publish\GTAVI 一键玩.exe`。发布时可运行 `./bundles/ReleaseNotices.ps1 | Set-Content -Encoding utf8 ./artifacts/publish/LICENSES.txt`，从本次构建的已校验组件生成许可附件。

运行 `dotnet run --project tests/SaveChecks.csproj -c Release` 可在临时安装目录测试存档导入、导出与中断恢复。
准备好上述组件后，追加 `-- --runtimes` 可测试离线部署、平台切换、原生修改器加载、社区插帧、帧率设置和还原。
追加 `-- --fork-live` 可核验 Continued、Reborn、Anachronic 和 Clancy 的正式版元数据与下载包。`-- --fork-packages <目录>` 使用 Continued、Anachronic、Clancy 的正式包验证部署、修复和启动参数。另可分别追加 `-- --continued-native <目录>`、`-- --reborn <目录>`、`-- --lmb-native <目录>`，目录可指向启动器旁的 `optional`。这些本地包测试从指定目录或已有组件中读取依赖，缺少必要文件时会报错。测试模拟 Anachronic 和 LMB 本机准备结果，不运行游戏。

测试 Continued、Reborn 和 LMB 时，若构建未内嵌修改器，请将 `Kerosene-0.15.0-alpha-larp.zip` 放入测试目录。也可以用环境变量 `LARP_MANAGER_TEST_TRAINER_ZIP` 指定本地原包，优先于内嵌包。

正式版不打包启动器的体感组件。相关源码和测试保留在项目中，详见[开发构建说明](gyro/README.md)和 [SDL 许可](gyro/NOTICE.txt)。

## 许可证

启动器源码采用 MIT 许可证。内置的 LarpCity 和 VODKA 引擎采用 GPL-3.0-or-later，保留原包和许可。以下链接对应三份构建的上游源码。[启动器 MIT 许可证](LICENSE) · [.NET 第三方声明](THIRD-PARTY-NOTICES.txt) · [LARP 1.4.0 源码归档（NVIDIA 和 AMD）](https://git.larpcity.xyz/larpcity/larp/archive/v1.4.0.tar.gz) · [VODKA 0.9.2 源码归档](https://git.gtahub.st/github/git.vodka.build--skuza--vodka/releases/download/v0.9.2/vodka-v0.9.2-source.tar.gz)

Kerosene 与 ViceHook 随包提供原作者的许可和第三方声明，安装后可在 `.larp-manager/kerosene/licenses` 查看。[修改器源码](https://github.com/ACDevkit/Kerosene/tree/b811081d50ae3c2062f5ef79d50c26043cdca6e1) · [快捷工具许可](trainer/NOTICE.txt)

社区 DLSS-G 组件包含 sdli1995 的适配程序、来自 NVIDIA 计算内核的二进制资源，以及 NVIDIA 的运行库和 Streamline 插件。各部分沿用上游许可。启用后，组件原始声明随文件部署在 LARP 安装目录的 `.larp-manager/dlssg` 下。[社区组件第三方声明](https://github.com/sdli1995/dlssg_for_sm86/blob/0.4.3-bugfix2/THIRD_PARTY_NOTICES.txt) · [Streamline 许可](https://github.com/NVIDIAGameWorks/Streamline/blob/v2.14.16/license.txt)
