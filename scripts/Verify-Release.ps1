# Compare each published byte to its corresponding ZIP entry. No unpacking needed.
[CmdletBinding()]
param([switch]$VersionedPortable)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Push-Location -LiteralPath $root
try {
    $version = ([xml](Get-Content -Raw -LiteralPath .\src\SickPointer.csproj)).Project.PropertyGroup.Version
    $portable = if ($VersionedPortable) { "portable-$version" } else { 'portable' }
    foreach ($name in @('release', 'portable')) {
        $folder = Join-Path $root $name
        if ($name -eq 'portable') { $folder = Join-Path $root $portable }
        $zip = Join-Path $root "SickPointer-win-x64-$name.zip"
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $entries = $archive.Entries
            $expected = @(Get-ChildItem -LiteralPath $folder -File -Recurse | ForEach-Object {
                [IO.Path]::GetRelativePath($folder, $_.FullName).Replace('\','/')
            })
            if (Compare-Object -ReferenceObject $expected -DifferenceObject @($entries.FullName)) {
                throw "$name archive contents differ"
            }
            foreach ($entry in $entries) {
                if ($entry.FullName -match '\.(cur|ani|svg|json)$') {throw "Local data in archive: $($entry.FullName)"}
                $stream = $entry.Open()
                try {
                    $item = Join-Path $folder $entry.FullName
                    if ((Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $item -Algorithm SHA256).Hash) {
                        throw "Content mismatch: $item"
                    }
                } finally { $stream.Dispose() }
            }
            $exe = Get-Item -LiteralPath (Join-Path $folder 'SickPointer.exe')
            if ($exe.VersionInfo.FileVersion -ne "$version.0") { throw "Unexpected version: $($exe.VersionInfo.FileVersion)" }
            Write-Output "PASS | $name $($exe.VersionInfo.FileVersion) verified $($entries.Count) files"
        } finally { $archive.Dispose() }
    }
    $targets = @('release\SickPointer.exe', "$portable\SickPointer.exe", 'SickPointer-source.zip',
        'SickPointer-win-x64-release.zip', 'SickPointer-win-x64-portable.zip')
    $digest = foreach ($item in $targets) {
        ((Get-FileHash -LiteralPath $item -Algorithm SHA256).Hash + '  ' + $item)
    }
    Set-Content -LiteralPath .\SHA256SUMS.txt -Value $digest -Encoding ascii
} finally { Pop-Location }
