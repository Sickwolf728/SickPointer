# Build a source archive from the explicit project list; exclude runtimes, caches and build output.
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Push-Location -LiteralPath $root
try {
    $parts=@('README.md','SickPointer.sln','.gitignore','.gitattributes','src','sdk','scripts','tests','docs')
    $files=$parts | ForEach-Object {Get-ChildItem -LiteralPath $_ -File -Recurse} |
        Where-Object {
            $rel=[IO.Path]::GetRelativePath($root,$_.FullName).Replace('\','/')
            $rel -match '^src/Languages/(zh|en|ja|ko|es)\.json$' -or
            $rel -match '^docs/(快速开始\.txt|START\.txt|((en|ja|ko|es)/)?(SickPointer\.gif|Independent\.png)|(en|ja|ko|es)/QUICKSTART\.txt)$' -or
            ($rel -notmatch '/(obj|bin)/' -and $_.Extension -in '.md','.sln','.cs','.csproj','.manifest','.ico','.xaml','.ps1','.cjs','.gitignore','.gitattributes')
        }
    $out=Join-Path $root 'SickPointer-source.zip'
    $stream=[IO.File]::Create($out)
    try {
        $archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true)
        try {
            foreach($file in $files) {
                $path=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,"SickPointer/$path")
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    $check=[IO.Compression.ZipFile]::OpenRead($out)
    try {
        if($check.Entries.Count -ne $files.Count) {throw '文件数不符'}
        foreach($entry in $check.Entries) {
            if (!$entry.FullName.StartsWith('SickPointer/')){throw '条目名称不符'}
            $s=$entry.Open()
            try {
                $original=Join-Path $root $entry.FullName.Substring(12)
                if ((Get-FileHash -InputStream $s).Hash -ne (Get-FileHash -LiteralPath $original).Hash) {throw "内容不符 $original"}
            } finally {$s.Dispose()}
        }
        Write-Output "Source archive verified $($check.Entries.Count) files"
    } finally {$check.Dispose()}
} finally { Pop-Location }
