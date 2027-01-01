# Run from the repository root in PowerShell 7 after dotnet publish.
$ErrorActionPreference = 'Stop'
$files = @(Get-ChildItem bin/Release/net10.0-windows/win-x64/publish -Force)
if ($files.Count -ne 1 -or $files[0].Name -cne 'MacConnect.exe') {
    throw 'Expected only MacConnect.exe in the publish folder'
}
$exe = $files[0]
$version = '1.0.0.' + (git rev-list --count HEAD)
if ($LASTEXITCODE -or $exe.VersionInfo.FileVersion -ne $version -or $exe.VersionInfo.ProductVersion -ne $version) {
    throw "Expected file and product version $version"
}

# The managed assembly and its compressed portable PDB are inside the app host.
$bytes = [IO.File]::ReadAllBytes($exe.FullName)
$offset = [Text.Encoding]::Latin1.GetString($bytes).IndexOf('MPDB', [StringComparison]::Ordinal)
if ($offset -lt 0) { throw 'Embedded debug symbols missing' }
$stream = [IO.MemoryStream]::new($bytes, $offset + 8, $bytes.Length - $offset - 8)
$zip = [IO.Compression.DeflateStream]::new($stream, [IO.Compression.CompressionMode]::Decompress)
$pdb = [IO.MemoryStream]::new()
try {
    $zip.CopyTo($pdb)
    $pdb.Position = 0
    $provider = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($pdb)
    $reader = $provider.GetMetadataReader()
    if (!$reader.Documents.Count) { throw 'No source documents found' }
    foreach ($handle in $reader.Documents) {
        $name = $reader.GetString($reader.GetDocument($handle).Name)
        if (!$name.StartsWith('/_/')) { throw 'Embedded source path is not mapped' }
    }
    Write-Host "Verified $version and $($reader.Documents.Count) mapped source paths"
} finally {
    if ($provider) { $provider.Dispose() }
    $pdb.Dispose()
    $zip.Dispose()
    $stream.Dispose()
}
return $version
