# Puts together the folder that goes on her PC: a clean Streamer.bot with the CozyBot action, the bot and the guides.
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
Copy-Item (Join-Path $root 'restart-bot.cmd'), (Join-Path $root 'make-shortcuts.cmd') $gift

$style = 'body{font:16px/1.6 "Segoe UI",sans-serif;max-width:44rem;margin:2rem auto;padding:0 1rem;color:#222}table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:.3rem .8rem .3rem 0;border-bottom:1px solid #ddd;vertical-align:top}code{background:#f1efec;padding:.1em .35em;border-radius:3px}td:first-child{white-space:nowrap}@media print{body{font-size:11px;margin:0}}'
foreach ($page in @{ File = 'setup.md'; Name = 'Start here' }, @{ File = 'commands.md'; Name = 'Commands' }) {
    $body = (ConvertFrom-Markdown -LiteralPath (Join-Path $root "docs\$($page.File)")).Html
    [IO.File]::WriteAllText("$gift\$($page.Name).html", "<!doctype html><html lang=`"en`"><meta charset=`"utf-8`"><title>$($page.Name)</title><style>$style</style>$body</html>")
}
Write-Host "Ready: $gift"
