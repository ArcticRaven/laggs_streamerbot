# Builds the bot and its helper into dist\<version>\. -Install also puts that version in bot\versions.
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$src = Join-Path $root 'src'
if (-not $Version) { $Version = ([xml](Get-Content -Raw (Join-Path $src 'Directory.Build.props'))).SelectSingleNode('//Version').InnerText }

foreach ($project in 'CozyBot\CozyBot.csproj', 'Helper\CozyBotHelper.csproj') {
    dotnet build (Join-Path $src $project) -c Release "-p:Version=$Version" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "$project did not build." }
}

$dist = Join-Path $root "dist\$Version"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory $dist | Out-Null
Copy-Item (Join-Path $src 'CozyBot\bin\Release\net481\merged\CozyBot.dll') $dist
Copy-Item (Join-Path $src 'Helper\bin\Release\net481\CozyBotHelper.exe') $dist
foreach ($folder in 'Panel', 'Overlay', 'Defaults') {
    Copy-Item (Join-Path $src $folder) (Join-Path $dist $folder.ToLowerInvariant()) -Recurse
}
$actions = Join-Path $root 'actions'
if (Get-ChildItem $actions -File -ErrorAction Ignore) { Copy-Item $actions (Join-Path $dist 'actions') -Recurse }
Write-Host "Built $dist"

if ($Install) {
    $target = Join-Path $root "bot\versions\$Version"
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    New-Item -ItemType Directory (Split-Path $target) -Force | Out-Null
    Copy-Item $dist $target -Recurse
    $current = Join-Path $root 'bot\current.txt'
    if (-not (Test-Path $current)) { [IO.File]::WriteAllText($current, $Version) }
    Write-Host "Installed $target. Active version: $([IO.File]::ReadAllText($current).Trim())"
}
