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
