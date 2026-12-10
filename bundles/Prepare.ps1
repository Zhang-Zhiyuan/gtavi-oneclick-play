param([string]$SourceDirectory, [string]$Destination = (Join-Path $PSScriptRoot '../artifacts/bundles'))
$ErrorActionPreference = 'Stop'
[IO.Directory]::CreateDirectory($Destination) | Out-Null
$pins = @(
    foreach ($item in (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'stable.json') | ConvertFrom-Json)) {
        [PSCustomObject]@{ Asset=$item.Asset; Sha256=$item.Sha256; Bytes=$item.Bytes; Url="https://github.com/larpcity/larp/releases/download/$($item.Tag)/$($item.Asset)" }
    }
    foreach ($vendor in 'nvidia','amd') {
        $asset = "larp-keycaps-v1.3.0-$vendor.exe"
        $digest = (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot "keycaps-$vendor.sha256")).Trim()
        [PSCustomObject]@{ Asset=$asset; Sha256=$digest; Bytes=$null; Url="https://github.com/Zhang-Zhiyuan/gtavi-oneclick-play/releases/download/v1.7.0/$asset" }
    }
)
foreach ($item in $pins) {
    $target = Join-Path $Destination $item.Asset
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target).Hash -eq $item.Sha256) { continue }
    $part = $target + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    try {
        if ($SourceDirectory) {
            $from = Join-Path $SourceDirectory $item.Asset
            if (!(Test-Path -LiteralPath $from)) { $from = Join-Path $SourceDirectory ($item.Sha256 + '-' + $item.Asset) }
            Copy-Item -LiteralPath $from -Destination $part
        }
        else { Invoke-WebRequest -Uri $item.Url -OutFile $part }
        if (($item.Bytes -and (Get-Item -LiteralPath $part).Length -ne $item.Bytes) -or (Get-FileHash -LiteralPath $part).Hash -ne $item.Sha256) {
            throw "SHA-256 or size mismatch: $($item.Asset)"
        }
        Move-Item -LiteralPath $part -Destination $target -Force
    } finally { if ([IO.File]::Exists($part)) { [IO.File]::Delete($part) } }
}
