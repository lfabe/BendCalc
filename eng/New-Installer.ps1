[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Makensis,
    [Parameter(Mandatory)] [string]$OutputDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$')] [string]$Version
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Packaging with this script requires a Windows build host.' }
$repo = Split-Path -Parent $PSScriptRoot
$compiler = (Get-Command -Name $Makensis -CommandType Application -ErrorAction Stop).Source
$output = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($output) | Out-Null
$stage = Join-Path $output ('build-' + [Guid]::NewGuid().ToString('N'))
$artifact = Join-Path $output "BendCalc-$Version-win-x64-setup.exe"
if ((Test-Path -LiteralPath $artifact) -or (Test-Path -LiteralPath ($artifact + '.sha256'))) { throw "Refusing to overwrite files for: $artifact" }
[IO.Directory]::CreateDirectory($stage) | Out-Null
$publish = Join-Path $stage 'publish'
$project = Join-Path $repo 'src/BendCalc.Desktop/BendCalc.Desktop.csproj'
$temporaryInstaller = Join-Path $stage 'BendCalc-setup.exe'

function Escape-NsisLiteral([string]$Value) {
    if ($Value -match '["\r\n\x00]') { throw 'An installer path cannot be represented safely.' }
    return $Value.Replace('$', '$$')
}
function Assert-NoLink([System.IO.FileSystemInfo]$Item) {
    if ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected link in publish tree: $($Item.Name)" }
}
Push-Location -LiteralPath $repo
try {
    & dotnet publish $project --configuration Release --runtime win-x64 --self-contained true '-m:1' --disable-build-servers --output $publish "-p:Version=$Version" '-p:BendCalcPackagingLock=true' '-p:DebugType=None' '-p:DebugSymbols=false' '-p:ContinuousIntegrationBuild=true'
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit $LASTEXITCODE" }
    if (-not (Test-Path -LiteralPath (Join-Path $publish 'BendCalc.Desktop.exe') -PathType Leaf)) {
        throw 'The published output is missing the application executable.'
    }
    $items = @(Get-ChildItem -LiteralPath $publish -Recurse -Force)
    $items | ForEach-Object { Assert-NoLink $_ }
    $files = @($items | Where-Object { -not $_.PSIsContainer } | Sort-Object FullName)
    if ($files.Count -eq 0) { throw 'Publish directory is empty.' }
    if ($files | Where-Object { $_.Extension -in @('.pdb','.dbg','.mdb') }) {
        throw 'Debug symbols must not be distributed.'
    }
    $install = foreach ($file in $files) {
        $r = [IO.Path]::GetRelativePath($publish, $file.FullName)
        if ([IO.Path]::IsPathRooted($r) -or $r.StartsWith('..\', [StringComparison]::Ordinal) -or $r -match '[*?]') {
            throw 'Unsafe payload path.'
        }
        $d = [IO.Path]::GetDirectoryName($r)
        $destination = if ([string]::IsNullOrEmpty($d)) { '$INSTDIR\app' } else { '$INSTDIR\app\' + (Escape-NsisLiteral $d) }
        'SetOutPath "' + $destination + '"'
        'IfErrors bendcalc_ioerror'
        'File "' + (Escape-NsisLiteral $file.FullName) + '"'
        'IfErrors bendcalc_ioerror'
    }
    $check = foreach ($file in $files) {
        $r = [IO.Path]::GetRelativePath($publish, $file.FullName)
        'IfFileExists "$INSTDIR\app\' + (Escape-NsisLiteral $r) + '" bendcalc_conflict'
    }
    $remove = @(
        foreach ($file in $files) {
            $r = [IO.Path]::GetRelativePath($publish, $file.FullName)
            'Delete "$INSTDIR\app\' + (Escape-NsisLiteral $r) + '"'
        }
        foreach ($dir in ($items | Where-Object PSIsContainer | Sort-Object { $_.FullName.Length } -Descending)) {
            $r = [IO.Path]::GetRelativePath($publish, $dir.FullName)
            'RMDir "$INSTDIR\app\' + (Escape-NsisLiteral $r) + '"'
        }
        'RMDir "$INSTDIR\app"'
    )
    $instNsh = Join-Path $stage 'install.nsh'
    $removeNsh = Join-Path $stage 'remove.nsh'
    $checkNsh = Join-Path $stage 'check.nsh'
    $encoding = [Text.UTF8Encoding]::new($true, $true)
    [IO.File]::WriteAllLines($checkNsh, [string[]]$check, $encoding)
    [IO.File]::WriteAllLines($instNsh, [string[]]$install, $encoding)
    [IO.File]::WriteAllLines($removeNsh, [string[]]$remove, $encoding)
    $nsi = Join-Path $repo 'setup/BendCalc.nsi'
    & $compiler "/DOUTPUT=$temporaryInstaller" "/DINSTALL_INSTRUCTIONS=$instNsh" "/DREMOVE_INSTRUCTIONS=$removeNsh" "/DCHECK_INSTRUCTIONS=$checkNsh" "/DVERSION=$Version" $nsi
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $temporaryInstaller -PathType Leaf)) {
        throw "makensis failed with exit $LASTEXITCODE"
    }
    $hash = (Get-FileHash -LiteralPath $temporaryInstaller -Algorithm SHA256).Hash.ToLowerInvariant()
    $stagedHash = Join-Path $stage 'installer.sha256'
    [IO.File]::WriteAllText($stagedHash, "$hash  $([IO.Path]::GetFileName($artifact))`n", [Text.UTF8Encoding]::new($false))
    $finalHash = $artifact + '.sha256'
    [IO.File]::Move($stagedHash, $finalHash, $false)
    try { [IO.File]::Move($temporaryInstaller, $artifact, $false) }
    catch {
        # Only roll back our newly created sidecar, never an artifact or a different file.
        if ((Test-Path -LiteralPath $finalHash -PathType Leaf) -and
            ([IO.File]::ReadAllText($finalHash).StartsWith("$hash ", [StringComparison]::Ordinal))) {
            [IO.File]::Delete($finalHash)
        }
        throw
    }
    Get-Item -LiteralPath $artifact | Select-Object Name, Length, @{n='SHA256';e={$hash}}
} finally {
    Pop-Location
    $stageEntry = Get-Item -LiteralPath $stage -ErrorAction SilentlyContinue
    if ($stageEntry -and -not ($stageEntry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($stage, $true)
    }
}
