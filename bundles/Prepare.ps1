param([string]$SourceDirectory, [string]$Destination = (Join-Path $PSScriptRoot '../artifacts/bundles'))
$ErrorActionPreference = 'Stop'
[IO.Directory]::CreateDirectory($Destination) | Out-Null
foreach ($item in (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'stable.json') | ConvertFrom-Json)) {
    $target = Join-Path $Destination $item.Asset
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $item.Sha256) { continue }
    $part = $target + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        if ($SourceDirectory) {
            $from = Join-Path $SourceDirectory $item.Asset
            if (!(Test-Path -LiteralPath $from)) { $from = Join-Path $SourceDirectory ($item.Sha256 + '-' + $item.Asset) }
            Copy-Item -LiteralPath $from -Destination $part
        }
        else { Invoke-WebRequest -Uri ("https://github.com/larpcity/larp/releases/download/" + $item.Tag + '/' + $item.Asset) -OutFile $part }
        if ((Get-Item -LiteralPath $part).Length -ne $item.Bytes -or (Get-FileHash -LiteralPath $part).Hash -ne $item.Sha256) {
            throw "SHA-256 or size mismatch: $($item.Asset)"
        }
        Move-Item -LiteralPath $part -Destination $target -Force
    } finally { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
}

$engineName = 'larp-high-fps-v1.3.0-nvidia.exe'
$digest = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'high-fps.sha256') -Raw).Trim()
$enginePath = Join-Path $Destination $engineName
if ((Test-Path -LiteralPath $enginePath) -and (Get-FileHash -LiteralPath $enginePath).Hash -eq $digest) { return }
$part = $enginePath + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
try {
    if ($SourceDirectory) { Copy-Item -LiteralPath (Join-Path $SourceDirectory $engineName) -Destination $part }
    else { Invoke-WebRequest -Uri ("https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/download/v1.5.1/" + $engineName) -OutFile $part }
    if ((Get-FileHash -LiteralPath $part).Hash -ne $digest) { throw "SHA-256 mismatch: $engineName" }
    Move-Item -LiteralPath $part -Destination $enginePath -Force
} finally { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
