# Builds, packs and signs a release into dist\release-<version>\. Only -Publish puts it on GitHub.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][ValidateCount(1, 5)][string[]]$Notes,
    [string]$Key = (Join-Path $HOME '.cozybot\signing-key.xml'),
    [int]$MinLoader = 1,
    [string]$MinStreamerBot = '1.0.7',
    [string]$TestedStreamerBot = '1.0.7',
    [switch]$DbBreaking,
    [switch]$NeedsRestart,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$root = Split-Path $PSScriptRoot
$Key = (Resolve-Path -LiteralPath $Key).ProviderPath
$rsa = [Security.Cryptography.RSA]::Create()
$rsa.FromXmlString([IO.File]::ReadAllText($Key))

$update = Get-Content -Raw (Join-Path $root 'src\Defaults\update.json') | ConvertFrom-Json
$problem = if (-not $update.repo) { 'update.json has no repo, so this version would never look for updates.' }
    elseif ($update.publicKey -ne $rsa.ToXmlString($false)) { 'The signing key does not match the public key in update.json, so her bot would refuse later updates.' }
if ($problem -and $Publish) { throw $problem }
if ($problem) { Write-Warning $problem }

function Read-Number([string]$File, [string]$Name) {
    $text = [IO.File]::ReadAllText((Join-Path $root $File))
    if ($text -notmatch "const int $Name = (\d+);") { throw "$Name was not found in $File." }
    [int]$Matches[1]
}
$loader = Read-Number 'src\Loader\Loader.cs' 'LoaderVersion'
$schema = Read-Number 'src\CozyBot\Core\Store.cs' 'Schema'

& (Join-Path $PSScriptRoot 'build.ps1') -Version $Version
$dist = Join-Path $root "dist\$Version"
$out = Join-Path $root "dist\release-$Version"
$types = [regex]::Matches([regex]::Match([IO.File]::ReadAllText((Join-Path $root 'src\CozyBot\Updates\UpdateFiles.cs')), 'string\[\] Types = \{(.+?)\}').Groups[1].Value, '"(\.\w+)"') | ForEach-Object { $_.Groups[1].Value }
$refused = Get-ChildItem $dist -Recurse -File | Where-Object { $_.Extension -notin $types -and $_.Name -notin 'CozyBot.dll', 'CozyBotHelper.exe' }
if (-not $types -or $refused) { throw "Her bot would refuse this update because of: $($refused.Name -join ', ')" }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null

# Packed by hand because Compress-Archive in Windows PowerShell writes backslashes, which the updater refuses.
$zipFile = Join-Path $out "cozybot-$Version.zip"
$hashes = [ordered]@{}
$stream = [IO.File]::Create($zipFile)
$zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem $dist -Recurse -File | Sort-Object FullName) {
        $name = $file.FullName.Substring($dist.Length + 1).Replace('\', '/')
        $hashes[$name] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $bytes = [IO.File]::ReadAllBytes($file.FullName)
        $entry = $zip.CreateEntry($name).Open()
        $entry.Write($bytes, 0, $bytes.Length)
        $entry.Dispose()
    }
}
finally { $zip.Dispose(); $stream.Dispose() }
$size = (Get-Item $zipFile).Length
if ($size -gt 50MB) { throw 'The zip is over 50 MB, which the updater refuses.' }

$manifest = [ordered]@{
    version = $Version
    notes = $Notes
    zipSha256 = (Get-FileHash -LiteralPath $zipFile -Algorithm SHA256).Hash.ToLowerInvariant()
    zipSize = $size
    files = $hashes
    minLoader = $MinLoader
    actionsVersion = $loader
    minStreamerBot = $MinStreamerBot
    testedStreamerBot = $TestedStreamerBot
    dbSchema = $schema
    dbBreaking = [bool]$DbBreaking
    needsRestart = [bool]$NeedsRestart
} | ConvertTo-Json -Depth 4
$manifestFile = Join-Path $out 'manifest.json'
$signatureFile = Join-Path $out 'manifest.sig'
[IO.File]::WriteAllText($manifestFile, $manifest)
$signature = $rsa.SignData([IO.File]::ReadAllBytes($manifestFile),
    [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
[IO.File]::WriteAllBytes($signatureFile, $signature)
# Installing this folder by hand gives the same files as an update.
Copy-Item $manifestFile $dist
Write-Host "Signed release in $out"

if (-not $Publish) { Write-Host 'Nothing was published. Add -Publish to put it on GitHub.'; return }
if ($update.api -ne 'https://api.github.com') { throw 'update.json does not point at GitHub. Upload the three files to the release by hand.' }
$notesFile = Join-Path $out 'notes.txt'
[IO.File]::WriteAllText($notesFile, (($Notes | ForEach-Object { "- $_" }) -join "`n"))
gh release create "v$Version" $zipFile $manifestFile $signatureFile --repo $update.repo --title $Version --notes-file $notesFile
if ($LASTEXITCODE -ne 0) { throw 'GitHub did not take the release.' }
