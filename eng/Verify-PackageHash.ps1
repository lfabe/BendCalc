[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Package,
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Fa-f0-9]{64}$')]
    [string]$ExpectedSha256
)
$ErrorActionPreference='Stop'
if (-not (Test-Path -LiteralPath $Package -PathType Leaf)) {
    throw 'Package does not exist or is not a file.'
}
$actual = (Get-FileHash -LiteralPath $Package -Algorithm SHA256).Hash
if (-not [string]::Equals($actual, $ExpectedSha256, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Package hash does not match the reviewed artifact.'
}
Get-Item -LiteralPath $Package | Select-Object Name, Length, @{n='SHA256';e={$actual}}
