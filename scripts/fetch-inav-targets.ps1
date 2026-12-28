# Downloads target.h and target.c of every target listed in data/targets/targets.json from the iNav repository (GPL-3) at the
# pinned tag into data/targets/<TARGET>/ (git-ignored). `check-targets` compares the catalog pinouts with these files.
param(
    [string]$Root = (Join-Path $PSScriptRoot "..\data\targets")
)

$ErrorActionPreference = "Stop"
$config = Get-Content -Raw -Encoding UTF8 (Join-Path $Root "targets.json") | ConvertFrom-Json
$tag = $config.inavTag

foreach ($target in ($config.targets.PSObject.Properties.Value | Sort-Object -Unique)) {
    $dir = Join-Path $Root $target
    New-Item -ItemType Directory -Force $dir | Out-Null
    foreach ($file in "target.h", "target.c") {
        $url = "https://raw.githubusercontent.com/iNavFlight/inav/$tag/src/main/target/$target/$file"
        $out = Join-Path $dir $file
        # Invoke-WebRequest throws on a non-200 answer (ErrorActionPreference = Stop).
        Invoke-WebRequest -Uri $url -OutFile $out -UseBasicParsing
        Write-Host "$target/$file <- $url"
    }
}
