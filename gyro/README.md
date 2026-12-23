# 手柄体感组件（仅供开发测试）

正式版暂时隐藏体感面板、停用检测命令，也不打包或加载本目录中的 SDL3.dll。旧版偏好里的体感模式按关闭处理，保存时保留灵敏度等参数。游戏内辅助瞄准和普通手柄输入独立工作。

下文只适用于显式传入 `-p:IncludeGyro=true` 的开发构建。默认构建的 `--gyro` 和 `--gyro-devices` 检查会验证旧设置、启动环境和命令行入口无法启用体感。

两套引擎通过 `LARP_SDL_PATH` 指定包含 `SDL3.dll` 的目录。[LARP 1.3.1](https://git.larpcity.xyz/larpcity/larp/src/tag/v1.3.1/crates/larp-hle/src/modules/gameinput/sdl.rs) 和 [VODKA 0.7.3](https://git.vodka.build/skuza/vodka/src/tag/v0.7.3/crates/larp-hle/src/modules/gameinput/sdl.rs) 都轮询 SDL 手柄轴。启动器只在用户启用体感时指定私有组件路径。关闭后恢复引擎的默认选择。手柄检测在独立进程中运行，不改变偏好。

组件基于 [SDL 3.4.20](https://github.com/libsdl-org/SDL/releases/tag/release-3.4.20)，原许可见 [NOTICE.txt](NOTICE.txt)。构建脚本给每个手柄添加独立滤波状态，为传感器记录接收时间，在轮询后处理运动数据，并仅在读取右摇杆轴时混合结果。没有合适传感器的设备保持 SDL 的原始轴值。手柄的识别取决于它实际暴露的接口，未按品牌或设备名伪造读数。

## 构建

在 Windows x64、PowerShell 7 和 MinGW-w64 环境准备好 GCC、CMake、Ninja、tar。首次运行下载固定版本的 SDL 并验证 SHA-256。可提前把 `SDL3-3.4.20.tar.gz` 放到工作目录进行离线构建。请从仓库根目录运行。

```powershell
.\gyro\Build.ps1
```

脚本输出 `gyro/SDL3.dll`、`gyro/SDL3.sha256` 和许可文件。更换工具链可能改变二进制摘要。修改头文件后可用 `-Incremental` 复用当前构建目录。发布前和运行时都校验二进制文件。单文件启动器将组件放在 `%LOCALAPPDATA%\LarpManager\gyro\<SHA256>`。

## 验证

启动器通过独立的 `--probe-gyro --live` 进程实时显示每只手柄的左扳机行程、校准状态和体感输出。未接手柄时约 5 秒结束，接入后预留 8 秒，反复重新连接最多检测 12 秒。单独运行 `--probe-gyro` 仍输出一次纯文本结果。两种检测都不会改动偏好或写入右摇杆轴。

```powershell
$work = Resolve-Path .\artifacts\gyro
$src = Join-Path $work 'SDL3-3.4.20'
$build = Join-Path $work 'build'
gcc -std=c11 -Wall -Wextra -Werror -O2 .\gyro\test-motion.c -lm -o "$work\test-motion.exe"
& "$work\test-motion.exe"
gcc -std=c11 -Wall -Wextra -Werror -O2 "-I$src\include" .\gyro\test-sdl.c "-L$build" -lSDL3 -luser32 -o "$build\test-sdl.exe"
& "$build\test-sdl.exe" off
& "$build\test-sdl.exe" foreground
dotnet run --project tests/SaveChecks.csproj -c Release -p:IncludeGyro=true -- --gyro
dotnet run --project tests/SaveChecks.csproj -c Release -p:IncludeGyro=true -- --gyro-devices
```

`test-motion` 使用确定的纳秒时间戳，覆盖校准、触发、失焦、异常输入、滤波和摇杆合成。`test-sdl` 用 [SDL 虚拟传感器](https://wiki.libsdl.org/SDL3/SDL_SendJoystickVirtualSensorData) 模拟一只有陀螺仪的手柄和一只普通手柄。它会短暂显示一个小窗口，`foreground` 要求该窗口实际取得焦点。无前台权限时用 `on` 检查后台保护，不能凭后台用例判断转动是否能输出到右摇杆。虚拟手柄不验证具体机型的固件、连接模式或握持手感。

`ONECLICK_GYRO` 只传给本次游戏进程。逗号分隔的七个整数依次表示启用方式、灵敏度百分比、垂直比例百分比、死区补偿百分比、防抖档位、水平轴模式和反向标志。默认关闭，按住左扳机的推荐参数为 `1,100,80,14,1,0,0`。速度单位为弧度每秒，重力投影采用 [SDL 传感器坐标](https://wiki.libsdl.org/SDL3/SDL_SensorType)。

检测进程中的预览使用同一套输入和滤波逻辑，状态与引擎输出分开。它只在检测期间读取扳机、背键、转动和摇杆变化。三种触发组合由 `--gyro-devices` 在真实 SDL 组件中依次测试，每次用四只虚拟手柄测试输入，另外模拟接收器中途切换模式。用例覆盖普通手柄、独立右侧陀螺仪、启动时一直按住左扳机和正常校准的手柄。
