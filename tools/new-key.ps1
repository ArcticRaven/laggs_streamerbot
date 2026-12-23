# Makes the key that signs releases. Run once. The private half stays outside the repository.
# Keep an offline copy: without it her bot refuses every later update until one is installed by hand.
param(
    [string]$Path = (Join-Path $HOME '.cozybot\signing-key.xml'),
    [string]$UpdateFile = (Join-Path (Split-Path $PSScriptRoot) 'src\Defaults\update.json')
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot)).TrimEnd('\') + '\'
$Path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
$UpdateFile = (Resolve-Path -LiteralPath $UpdateFile).ProviderPath
if ($Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw 'The private key may not be inside the repository.' }
if (Test-Path -LiteralPath $Path) { throw "$Path already exists. A new key would lock her out of updates, so nothing was changed." }

$update = Get-Content -Raw -LiteralPath $UpdateFile | ConvertFrom-Json
if ($update.publicKey) { throw "$UpdateFile already has a public key. Nothing was changed." }

$key = [Security.Cryptography.RSA]::Create(3072)
New-Item -ItemType Directory (Split-Path $Path) -Force | Out-Null
[IO.File]::WriteAllText($Path, $key.ToXmlString($true))
$update.publicKey = $key.ToXmlString($false)
[IO.File]::WriteAllText($UpdateFile, ($update | ConvertTo-Json))
Write-Host "Private key: $Path (copy it somewhere safe and offline)"
Write-Host "Public key written to $UpdateFile"
