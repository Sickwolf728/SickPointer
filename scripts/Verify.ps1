[CmdletBinding()]
param([switch]$Interactive,[switch]$Smoke,[switch]$PortableSmoke,[switch]$Motion,[switch]$Sdk,[switch]$VersionedPortable,[ValidateRange(1,600)][int]$IdleWait=45,
      [ValidateRange(3500,30000)][int]$IdleMilliseconds=3500)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
Push-Location -LiteralPath $root
try {
    if (($Interactive -or $Smoke -or $PortableSmoke) -and (Get-Process -Name SickPointer -ErrorAction SilentlyContinue)) {
        throw '为避免影响已有会话，请先退出已有的 SickPointer 实例。'
    }
    dotnet build .\SickPointer.sln -c Release --nologo -v:minimal
    if ($LASTEXITCODE -ne 0) {throw '编译失败'}
    $runner=Join-Path $root 'tests\bin\Release\net8.0-windows\win-x64\PointerChecks.exe'
    New-Item -Path .\artifacts -ItemType Directory -Force | Out-Null
    function Invoke-PointerCheck([string[]]$Group) {
        $report = Join-Path $root ('artifacts\'+($Group -join '-')+'.txt')
        & $runner @Group | Tee-Object -FilePath $report
        if($LASTEXITCODE -ne 0) {throw "未通过 $Group"}
    }
    Invoke-PointerCheck -Group @('unit','cursors','visual')
    Invoke-PointerCheck -Group @('languages')
    Invoke-PointerCheck -Group @('multi')
    Invoke-PointerCheck -Group @('multilinks')
    if ($Sdk) { Invoke-PointerCheck -Group @('multisdk') }
    if ($Motion) { Invoke-PointerCheck -Group @('motion') }
    function Wait-PointerTestIdle {
        if (-not ('PointerTestIdle' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PointerTestIdle {
    [StructLayout(LayoutKind.Sequential)] struct State { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref State state);
    public static uint Elapsed() {
        var state = new State { Size = 8 };
        return GetLastInputInfo(ref state) ? unchecked((uint)Environment.TickCount - state.Time) : 0;
    }
}
'@
        }
        $end = [DateTime]::UtcNow.AddSeconds($IdleWait)
        while ([PointerTestIdle]::Elapsed() -lt $IdleMilliseconds) {
            if ([DateTime]::UtcNow -ge $end) { throw '当前正在使用键鼠，暂缓桌面测试。' }
            Start-Sleep -Milliseconds 300
        }
        if (Get-Process -Name SickPointer -ErrorAction SilentlyContinue) {throw '控制台正在运行，跳过交互测试。'}
    }
    if ($Interactive) {
        Write-Output '即将打开短时桌面测试窗口和双人输入工作区，测试期间请保持鼠标静止。'
        Wait-PointerTestIdle
        Invoke-PointerCheck -Group @('desktop','workspace')
        Wait-PointerTestIdle
        Invoke-PointerCheck -Group @('panel')
    }
    if ($Smoke) {
        Wait-PointerTestIdle
        & .\tests\Smoke.ps1 | Tee-Object -FilePath .\artifacts\smoke.txt
    }
    if ($PortableSmoke) {
        Wait-PointerTestIdle
        $version = ([xml](Get-Content -Raw -LiteralPath .\src\SickPointer.csproj)).Project.PropertyGroup.Version
        $portable = if ($VersionedPortable) { "portable-$version" } else { 'portable' }
        & .\tests\Smoke.ps1 -Executable ".\$portable\SickPointer.exe" | Tee-Object -FilePath .\artifacts\smoke-portable.txt
    }
} finally { Pop-Location }
