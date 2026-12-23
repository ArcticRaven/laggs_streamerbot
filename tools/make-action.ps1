# Writes the CozyBot action, with every trigger and the loader, as an actions.json for Streamer.bot 1.0.7.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$triggers = 101, 102, 103, 104, 105, 106, 107, 108, 111, 112, 118, 119, 120, 124, 127, 133, 135, 136, 137, 139, 140, 144, 145, 154, 155,
    159, 164, 173, 174, 175, 178, 179, 184, 186, 187, 188, 189, 190, 191, 463, 465, 466, 467, 472, 474, 475, 476, 477, 478, 479, 706,
    4001, 4002, 4003, 4006, 4007, 4008, 4009, 4012, 4014, 4016, 4017, 4018, 14001, 14002, 14003, 14004, 14005, 14006
$framework = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\'

# The same ids every time, so importing a newer action replaces the old one.
function Get-Id([string]$Name) {
    $hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("CozyBot $Name"))
    [guid]::new([byte[]]$hash[0..15]).ToString()
}

$loader = [ordered]@{
    name = 'Loader'; description = ''
    references = @('mscorlib.dll', 'System.dll', 'System.Core.dll' | ForEach-Object { $framework + $_ })
    byteCode = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $root 'src\Loader\Loader.cs')))
    precompile = $true; delayStart = $false; saveResultToVariable = $false; saveToVariable = ''
    id = Get-Id 'loader'; weight = 0.0; type = 99999; parentId = $null; enabled = $true; index = 0
}
$action = [ordered]@{
    id = Get-Id 'action'; queue = [guid]::Empty.ToString(); enabled = $true; excludeFromHistory = $true; excludeFromPending = $true
    name = 'CozyBot'; group = ''; alwaysRun = $true; randomAction = $false; concurrent = $true
    triggers = @($triggers | ForEach-Object { [ordered]@{ id = Get-Id "trigger $_"; type = $_; enabled = $true; exclusions = @() } })
    subActions = @($loader); collapsedGroups = @()
}
$file = [ordered]@{ version = 24; t = (Get-Date).ToString('o'); blocking = $false; collapsedGroups = @(); groups = @(); queues = @(); actions = @($action) }
[IO.File]::WriteAllText($Out, ($file | ConvertTo-Json -Depth 8 -Compress), [Text.UTF8Encoding]::new($true))
