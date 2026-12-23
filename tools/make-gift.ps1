# Puts together the folder that goes on her PC: a clean Streamer.bot with the CozyBot action, the bot and the setup guide.
# No accounts, viewers, logs or keys from this PC go in.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
& (Join-Path $PSScriptRoot 'build.ps1') -Version $Version

$gift = Join-Path $root 'dist\LaggieoBot'
if (Test-Path $gift) { Remove-Item -LiteralPath $gift -Recurse -Force }
New-Item -ItemType Directory "$gift\Streamer.bot\data", "$gift\bot\versions", "$gift\assets\images" | Out-Null

Get-ChildItem (Join-Path $root 'Streamer.bot') -Exclude data, logs, backup, *.WebView2 | Copy-Item -Destination "$gift\Streamer.bot" -Recurse
& (Join-Path $PSScriptRoot 'make-action.ps1') -Out "$gift\Streamer.bot\data\actions.json"
Copy-Item (Join-Path $root "dist\$Version") "$gift\bot\versions\$Version" -Recurse
[IO.File]::WriteAllText("$gift\bot\current.txt", $Version)
Copy-Item (Join-Path $root 'assets\sounds') "$gift\assets" -Recurse
Copy-Item (Join-Path $PSScriptRoot 'make-shortcuts.cmd') $gift
Copy-Item (Join-Path $PSScriptRoot 'restart-bot.cmd') "$gift\bot"

$style = 'body{font:16px/1.6 "Segoe UI",sans-serif;max-width:44rem;margin:2rem auto;padding:0 1rem;color:#222}code{background:#f1efec;padding:.1em .35em;border-radius:3px}@media print{body{font-size:11px;margin:0}}'
$body = (ConvertFrom-Markdown -LiteralPath (Join-Path $root 'docs\setup.md')).Html
[IO.File]::WriteAllText("$gift\Start here.html", "<!doctype html><html lang=`"en`"><meta charset=`"utf-8`"><title>Start here</title><style>$style</style>$body</html>")
Remove-Item -LiteralPath (Join-Path $root "dist\$Version") -Recurse
Write-Host "Ready: $gift"
