[CmdletBinding()]
param([switch]$SelfContained, [switch]$VersionedPortable)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Push-Location -LiteralPath $root
try {
    $out = if ($SelfContained) { 'portable' } else { 'release' }
    $destination=Join-Path $root $out
    if ($SelfContained -and $VersionedPortable) {
        $version = ([xml](Get-Content -Raw -LiteralPath .\src\SickPointer.csproj)).Project.PropertyGroup.Version
        $destination = Join-Path $root "portable-$version"
    }
    $binary=Join-Path $destination 'SickPointer.exe'
    if (Get-Process -Name SickPointer -ErrorAction SilentlyContinue | Where-Object Path -EQ $binary) {
        throw "发布目录中的程序正在使用，请先退出该版本。"
    }
    $contained=$SelfContained.IsPresent.ToString().ToLowerInvariant()
    dotnet publish .\src\SickPointer.csproj -c Release -r win-x64 --self-contained $contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o $destination --nologo
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败' }
    $sdk=Join-Path $destination 'sdk'
    New-Item -Path $sdk -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath .\sdk\pointer.cjs,.\sdk\practice.cjs,.\sdk\接入说明.md -Destination $sdk -Force
    Copy-Item -LiteralPath .\docs\快速开始.txt,.\docs\START.txt -Destination $destination -Force
    $guides=Join-Path $destination 'docs'
    foreach ($language in @('en','ja','ko','es')) {
        $folder=New-Item -Path (Join-Path $guides $language) -ItemType Directory -Force
        Copy-Item -LiteralPath ".\docs\$language\QUICKSTART.txt",".\docs\$language\SDK.md" -Destination $folder.FullName -Force
    }
    $zip=Join-Path $root "SickPointer-win-x64-$out.zip"
    $files=@($binary,$sdk,$guides,(Join-Path $destination '快速开始.txt'),(Join-Path $destination 'START.txt'))
    if ($SelfContained) {
        $notices=Join-Path $destination 'runtime-notices'
        New-Item -Path $notices -ItemType Directory -Force | Out-Null
        $assets=Get-Content .\src\obj\project.assets.json -Raw | ConvertFrom-Json
        $packages = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies
        foreach ($package in $packages) {
            if ($package.Name -notmatch '^Microsoft\.(WindowsDesktop|NETCore)\.App\.Runtime\.win-x64$') {continue}
            $version=$package.version.TrimStart('[').Split(',')[0]
            foreach ($location in $assets.packageFolders.PSObject.Properties.Name) {
                $folder=Join-Path $location "$($package.name)\$version"
                if (!(Test-Path -LiteralPath $folder)) {continue}
                $id=$package.name
                foreach ($license in (Get-ChildItem -LiteralPath $folder -File | Where-Object Name -Match '^LICENSE(\.TXT)?$|^THIRD-PARTY-NOTICES\.TXT$')) {
                    Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $notices "$id.$($license.Name)") -Force
                }
                break
            }
        }
        if ((Get-ChildItem -LiteralPath $notices -File).Count -lt 2) {throw '未找到运行时说明文件。'}
        $files+=$notices
    }
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    Get-FileHash -LiteralPath $binary,$zip -Algorithm SHA256 | Format-List
} finally { Pop-Location }
