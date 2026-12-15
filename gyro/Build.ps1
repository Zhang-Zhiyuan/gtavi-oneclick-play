# Rebuild the pinned, modified SDL gamepad backend with x64 MinGW, CMake and Ninja.
[CmdletBinding()]
param([string]$Workspace = (Join-Path $PSScriptRoot '..\artifacts\gyro'), [switch]$Incremental)
$ErrorActionPreference = 'Stop'
$Workspace = [IO.Path]::GetFullPath($Workspace)
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
$archive = Join-Path $Workspace 'SDL3-3.4.20.tar.gz'
$src = Join-Path $Workspace 'SDL3-3.4.20'
$sdk = Join-Path $Workspace 'build'
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri 'https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20.tar.gz' -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne 'F3BB06F55BED9557227A700AF2EA62E49497EBDF58037732A731A5FB3EF8581F') {
    throw 'Wrong upstream SDL digest'
}
if (!$Incremental -or !(Test-Path -LiteralPath "$sdk\CMakeCache.txt")) {
    tar -xf $archive -C $Workspace
    if ($LASTEXITCODE) { throw 'Extraction failed' }
    cmake -S $src -B $sdk -G Ninja -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF -DSDL_TEST_LIBRARY=OFF -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_INSTALL=OFF -DSDL_AUDIO=OFF -DSDL_RENDER=OFF -DSDL_GPU=OFF -DSDL_CAMERA=OFF -DSDL_OPENGL=OFF -DSDL_OPENGLES=OFF -DSDL_VULKAN=OFF -DSDL_VIDEO=ON -DSDL_HIDAPI=ON -DSDL_HIDAPI_JOYSTICK=ON -DSDL_VIRTUAL_JOYSTICK=ON -DSDL_JOYSTICK=ON -DSDL_XINPUT=ON "-DCMAKE_SHARED_LINKER_FLAGS=-Wl,--no-insert-timestamp -s -static-libgcc"
    if ($LASTEXITCODE) { throw 'SDL configuration failed' }
} else {
    # Always patch pristine sources, including when upgrading a prior build tree.
    tar -xf $archive -C $Workspace SDL3-3.4.20/src/joystick/SDL_gamepad.c SDL3-3.4.20/src/joystick/SDL_joystick.c SDL3-3.4.20/src/joystick/SDL_sysjoystick.h
    if ($LASTEXITCODE) { throw 'SDL input source extraction failed' }
}
$joystick = Join-Path $src 'src\joystick'
$utf8 = [Text.UTF8Encoding]::new($false)
$lf = [string][char]10
function Add-MotionCode([string]$file, [string]$anchor, [string]$insertion, [string]$scope = '') {
    $path = Join-Path $joystick $file
    $text = [IO.File]::ReadAllText($path).Replace(([string][char]13), '')
    if ($text.Contains($insertion)) { return }
    $start = $text.IndexOf($scope, [StringComparison]::Ordinal)
    if ($start -lt 0) { throw "Missing function $scope" }
    $i = $text.IndexOf($anchor, $start, [StringComparison]::Ordinal)
    if ($i -lt 0) { throw "SDL source mismatch in $file" }
    [IO.File]::WriteAllText($path, $text.Insert($i, $insertion + $lf), $utf8)
}
Add-MotionCode SDL_sysjoystick.h 'typedef struct SDL_JoystickSensorInfo' '#include "motion-samples.h"'
Add-MotionCode SDL_sysjoystick.h '    float data[3]; // If this needs to expand' '    OASamples oa_samples;'
Add-MotionCode SDL_joystick.c '                // Update internal sensor state' '                OA_Receive(&sensor->oa_samples, SDL_GetTicksNS(), data, num_values);'
Add-MotionCode SDL_gamepad.c '// The SDL gamepad structure' '#include "motion.h"'
Add-MotionCode SDL_gamepad.c '    Uint64 guide_button_down _guarded;' ("    OAGyroState oa_state, oa_probe; Uint64 oa_retry;" + $lf + "    int oa_gyro, oa_accel;")
Add-MotionCode SDL_gamepad.c 'void SDL_UpdateGamepads(void)' '#include "motion-sdl.h"'
Add-MotionCode SDL_gamepad.c '}' '    OA_Poll();' '    SDL_UpdateJoysticks();'
$axis = "    if (axis == SDL_GAMEPAD_AXIS_RIGHTX || axis == SDL_GAMEPAD_AXIS_RIGHTY) {" + $lf +
    "        result = OA_Mix(result, gamepad->oa_state.out[axis - SDL_GAMEPAD_AXIS_RIGHTX]);" + $lf + "    }"
Add-MotionCode SDL_gamepad.c '    SDL_UnlockJoysticks();' $axis 'Sint16 SDL_GetGamepadAxis('
foreach ($name in 'motion.h','motion-sdl.h','motion-samples.h') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $joystick
}
cmake --build $sdk --target SDL3-shared -j 6
if ($LASTEXITCODE) { throw 'SDL compilation failed' }
Copy-Item -LiteralPath "$sdk\SDL3.dll" -Destination $PSScriptRoot
[IO.File]::WriteAllText("$PSScriptRoot\SDL3.sha256", (Get-FileHash "$PSScriptRoot\SDL3.dll").Hash + $lf, $utf8)
$notice = [IO.File]::ReadAllLines("$src\LICENSE.txt") | ForEach-Object { $_.TrimEnd() }
[IO.File]::WriteAllText("$PSScriptRoot\NOTICE.txt", "Modified SDL 3.4.20 for GTAVI OneClick (Windows gamepad input, motion filter and sensor diagnostics)." +
    $lf + 'https://github.com/libsdl-org/SDL/releases/tag/release-3.4.20' + $lf + $lf +
    ($notice -join $lf).TrimEnd() + $lf, $utf8)
