[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Package,
    [Parameter(Mandatory)] [ValidatePattern('^[A-Fa-f0-9]{64}$')] [string]$ExpectedSha256,
    [Parameter(Mandatory)] [string]$OutputDirectory
)

$ErrorActionPreference='Stop'
$source=Get-Item -LiteralPath $Package
if ($source.PSIsContainer -or $source.Extension -ine '.exe' -or ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'Provide the actual installer file, not a folder or link.'
}
if ((Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash -ine $ExpectedSha256) {
    throw 'Installer differs from the reviewed artifact.'
}
$parent=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($parent) | Out-Null
$root=Join-Path $parent ("BendCalc-offline-" + [Guid]::NewGuid().ToString("N"))
$inputDir=Join-Path $root 'installer'
$evidenceDir=Join-Path $root 'evidence'
$config=Join-Path $root 'Offline-acceptance.wsb'
try {
    [IO.Directory]::CreateDirectory($inputDir) | Out-Null
    [IO.Directory]::CreateDirectory($evidenceDir) | Out-Null
    $local=Join-Path $inputDir $source.Name
    [IO.File]::Copy($source.FullName, $local, $false)
    $second=(Get-FileHash -LiteralPath $local -Algorithm SHA256).Hash
    if ($second -ine $ExpectedSha256) { throw 'Installer changed during copying.' }
    [IO.File]::WriteAllText(($local+'.sha256'), "$($second.ToLowerInvariant())  $($source.Name)`n",
        [Text.UTF8Encoding]::new($false))
    $settings=[Xml.XmlWriterSettings]::new()
    $settings.Indent=$true
    $settings.Encoding=[Text.UTF8Encoding]::new($false)
    $x=[Xml.XmlWriter]::Create($config,$settings)
    try {
        $x.WriteStartDocument()
        $x.WriteStartElement('Configuration')
        foreach ($option in @('VGpu','Networking','AudioInput','VideoInput','ClipboardRedirection','PrinterRedirection')) {
            $x.WriteElementString($option,'Disable')
        }
        $x.WriteStartElement('MappedFolders')
        foreach ($pair in @(
            @{ Host=$inputDir; Guest='C:\BendCalcInstaller'; ReadOnly='true' },
            @{ Host=$evidenceDir; Guest='C:\BendCalcEvidence'; ReadOnly='false' }
        )) {
            $x.WriteStartElement('MappedFolder')
            $x.WriteElementString('HostFolder',$pair.Host)
            $x.WriteElementString('SandboxFolder',$pair.Guest)
            $x.WriteElementString('ReadOnly',$pair.ReadOnly)
            $x.WriteEndElement()
        }
        $x.WriteEndElement()
        $x.WriteStartElement('LogonCommand')
        $x.WriteElementString('Command','explorer.exe C:\BendCalcInstaller')
        $x.WriteEndElement()
        $x.WriteEndElement()
        $x.WriteEndDocument()
    } finally { $x.Dispose() }
    [pscustomobject]@{ Configuration=$config; EvidenceFolder=$evidenceDir; Sha256=$second.ToLowerInvariant() }
} catch {
    $entry=Get-Item -LiteralPath $root -ErrorAction SilentlyContinue
    if ($entry -and -not ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($root,$true)
    }
    throw
}
