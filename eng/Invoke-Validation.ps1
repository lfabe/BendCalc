[CmdletBinding()]
param(
    [switch]$IncludeDesktop,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
function Invoke-DotNet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($args -join ' ') failed with exit $LASTEXITCODE"
    }
}
function Run-Checks([string]$Project) {
    if (-not (Test-Path -LiteralPath $Project -PathType Leaf)) {
        throw "Required test project missing: $Project"
    }
    Invoke-DotNet restore $Project --locked-mode '-m:1' --disable-build-servers
    Invoke-DotNet build $Project --configuration $Configuration --no-restore '-m:1' --disable-build-servers
    Invoke-DotNet run --project $Project --configuration $Configuration --no-build --no-restore
}
Push-Location -LiteralPath $repo
try {
    Invoke-DotNet --version
    foreach ($test in @(
        'tests/BendCalc.Application.UnitTests/BendCalc.Application.UnitTests.csproj',
        'tests/BendCalc.Desktop.SmokeTests/ViewModelTests/BendCalc.ViewModelTests.csproj',
        'tests/BendCalc.Calculations.UnitTests/BendCalc.Calculations.UnitTests.csproj',
        'tests/BendCalc.Geometry.UnitTests/BendCalc.Geometry.UnitTests.csproj',
        'tests/BendCalc.Infrastructure.UnitTests/BendCalc.Infrastructure.UnitTests.csproj',
        'tests/BendCalc.Optimization.UnitTests/BendCalc.Optimization.UnitTests.csproj',
        'tests/BendCalc.Dxf.UnitTests/BendCalc.Dxf.UnitTests.csproj',
        'tests/BendCalc.Spatial.UnitTests/BendCalc.Spatial.UnitTests.csproj',
        'tests/BendCalc.Technology.UnitTests/BendCalc.Technology.UnitTests.csproj',
        'tests/BendCalc.Reports.Pdf.UnitTests/BendCalc.Reports.Pdf.UnitTests.csproj',
        'tests/BendCalc.Profiles.ViewModelTests/BendCalc.Profiles.ViewModelTests.csproj',
        'tests/BendCalc.Sheet.ViewModelTests/BendCalc.Sheet.ViewModelTests.csproj',
        'tests/BendCalc.Coordinates.ViewModelTests/BendCalc.Coordinates.ViewModelTests.csproj'
    )) { Run-Checks $test }
    if ($IncludeDesktop) {
        if (-not $IsWindows) { throw 'Windows is required to run the Desktop test path.' }
        Run-Checks 'tests/BendCalc.Desktop.SmokeTests/BendCalc.Desktop.SmokeTests.csproj'
        Run-Checks 'tests/BendCalc.Advanced.SmokeTests/BendCalc.Advanced.SmokeTests.csproj'
    }
} finally {
    Pop-Location
}
