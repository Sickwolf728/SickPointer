param([string]$Executable = (Join-Path $PSScriptRoot '..\release\SickPointer.exe'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms

# Match the language the panel actually opened in, including a saved override.
# No user configuration needs to be read or changed by this test.
$catalogByTitle = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
$languageDir = Join-Path $PSScriptRoot '..\src\Languages'
foreach ($file in Get-ChildItem -LiteralPath $languageDir -File -Filter '*.json') {
    $catalog = Get-Content -LiteralPath $file.FullName -Encoding utf8 -Raw | ConvertFrom-Json
    foreach ($key in 'WindowTitle','PadCaption','PadStats','LibrarySummary','SeatSize','ActiveCount') {
        if ([string]::IsNullOrWhiteSpace($catalog.$key)) { throw "Missing $key in $($file.Name)" }
    }
    $catalogByTitle.Add($catalog.WindowTitle, $catalog)
}
if (!$catalogByTitle.Count) { throw 'No language catalogs found' }
$panelTitles = [regex]('\A(?:' + (($catalogByTitle.Keys | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\z')
$padTitles = $null

# Escape all translated text. Only the numbered fields are regular expressions.
function Expand-PanelPattern([string]$Template, [string[]]$Fields) {
    $pattern = [regex]::Escape($Template)
    for ($i = 0; $i -lt $Fields.Length; $i++) {
        $pattern = $pattern.Replace([regex]::Escape("{$i}"), $Fields[$i])
    }
    $pattern
}
function New-TestPadPattern([string]$Seat, [string]$Lines, [string]$Clicks, [string]$Wheel, [string]$Moves = '[0-9]+') {
    $caption = [regex]::Escape(($ui.PadCaption -f $Seat))
    $stats = Expand-PanelPattern $ui.PadStats @($caption, $Lines, $Clicks, $Wheel)
    # SP_CHECK_PADS appends non-localized diagnostics after the counters.
    [regex]("\A$stats  steps $Moves(?= |\z)")
}

# Process.MainWindowHandle may be an input indicator for a short time.
# Match our test process and the exact kind of window before interacting.
if (-not ('PointerTestWindow' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
public sealed class PointerTestWindow {
    delegate bool Callback(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Callback visit, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
    public int Id;
    public IntPtr Handle;
    public string MainWindowTitle;
    public static PointerTestWindow Find(int id, Regex titles) {
        PointerTestWindow hit=null;
        EnumWindows((h,unused) => {
            if (!IsWindowVisible(h) || GetWindowThreadProcessId(h,out int pid)==0 || pid!=id) return true;
            var text=new StringBuilder(300);
            GetWindowText(h,text,text.Capacity);
            var title=text.ToString();
            if (!title.StartsWith("SICK Pointer", StringComparison.Ordinal) || !titles.IsMatch(title)) return true;
            hit=new PointerTestWindow { Id=id, Handle=h, MainWindowTitle=title };
            return false;
        }, IntPtr.Zero);
        return hit;
    }
    public bool CloseMainWindow() {
        return GetWindowThreadProcessId(Handle,out int pid)!=0 && pid==Id &&
            PostMessage(Handle,0x10,IntPtr.Zero,IntPtr.Zero);
    }
}
'@
}

# Exercise only the freshly launched control panel. No automation of outside apps.
$exePath=(Resolve-Path -LiteralPath $Executable).Path
if (Get-Process -Name SickPointer -ErrorAction SilentlyContinue) {throw '已有控制台正在运行，避免干扰本次没有启动新实例。'}
$previousMetric=$env:SP_CHECK_PADS
$env:SP_CHECK_PADS="1"
try { $panel=Start-Process -FilePath $exePath -PassThru -WindowStyle Hidden }
finally { $env:SP_CHECK_PADS=$previousMetric }
function Wait-PanelTest([scriptblock]$Condition, [string]$Description) {
    $end=[DateTime]::UtcNow.AddSeconds(12)
    while([DateTime]::UtcNow -lt $end) {
        if (& $Condition) {Write-Output "PASS | $Description"; return}
        if($panel.HasExited) {throw "控制台过早退出 $($panel.ExitCode)"}
        Start-Sleep -Milliseconds 90
    }
    $labels = @(Get-TestPads | Select-Object -ExpandProperty MainWindowTitle)
    $status = if ($root) { (Find-PanelElement 'Info').Current.Name } else { 'missing localized panel' }
    throw "Timeout in $Description ($status; $($labels -join ' | '))"
}
function Find-PanelElement([string]$Id) {
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$Id)
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Invoke-PanelButton([string]$Id) {
    $button=Find-PanelElement $Id
    if(!$button -or $button.Current.ProcessId -ne $panel.Id) {throw "No test button $Id"}
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Get-TestPads {
    if (!$padTitles) { return }
    Get-Process -Name SickPointer -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $panel.Id -and $_.Path -eq $exePath } |
        ForEach-Object { $pad=[PointerTestWindow]::Find($_.Id,$padTitles); if($pad){$pad} }
}
try {
    $root = $null
    Wait-PanelTest { $null -ne [PointerTestWindow]::Find($panel.Id,$panelTitles) } "published executable starts"
    $view = [PointerTestWindow]::Find($panel.Id,$panelTitles)
    $ui = $catalogByTitle[$view.MainWindowTitle]
    $padTitles = [regex]('\A' + (Expand-PanelPattern $ui.PadCaption @('(?:[A-Z]+|[1-9][0-9]*)')) + '(?=\s|\z)')
    $root=[System.Windows.Automation.AutomationElement]::FromHandle($view.Handle)
    Wait-PanelTest { (Find-PanelElement 'TryBtn').Current.IsEnabled } "practice button enabled"
    $side=[System.Windows.Forms.Screen]::AllScreens | Where-Object { !$_.Primary } | Select-Object -First 1
    if ($side) {
        $move = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
        if ($move.CanMove) { $move.Move($side.WorkingArea.X+40,$side.WorkingArea.Y+55) }
    }
    Invoke-PanelButton Replay
    Wait-PanelTest { (Find-PanelElement 'SideToggle').Current.IsEnabled } "animation replay and sidebar available"
    Invoke-PanelButton SideToggle
    Invoke-PanelButton SideToggle
    Invoke-PanelButton TrialChoose
    Wait-PanelTest { (Find-PanelElement 'ChooseA').Current.IsEnabled -and (Find-PanelElement 'NewPack').Current.IsEnabled } "cursor library and new theme editor available"
    $libraryStatus=(Find-PanelElement 'Info').Current.Name
    $summary = Expand-PanelPattern $ui.LibrarySummary @('[0-9]+','[0-9]+')
    if ($libraryStatus -cnotmatch "\A$summary\z") { throw "Library not loaded $libraryStatus" }
    Write-Output "PASS | $libraryStatus"
    Invoke-PanelButton ChooseB
    Wait-PanelTest { (Find-PanelElement 'SizeLabel').Current.Name -ceq ($ui.SeatSize -f 'B') } "switch to B in published library without writing preferences"
    Invoke-PanelButton ChooseA
    Wait-PanelTest { (Find-PanelElement 'SizeLabel').Current.Name -ceq ($ui.SeatSize -f 'A') } "switch back to A"
    $trialTab=Find-PanelElement 'TrialTab'
    $trialTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Wait-PanelTest { (Find-PanelElement 'TryBtn').Current.IsEnabled } "return to practice"
    Invoke-PanelButton TryBtn
    Wait-PanelTest { @(Get-TestPads).Count -eq 2 } "two practice windows running"

    $cycle = New-TestPadPattern B '[0-9]+' '[1-9][0-9]*' '[1-9][0-9]*'
    Wait-PanelTest { @(Get-TestPads | Where-Object { $cycle.IsMatch($_.MainWindowTitle) }).Count -eq 1 } "B drawing cycle completed a click and scroll"
    $pads = @(Get-TestPads)
    $pads | Select-Object MainWindowTitle,Id | Format-List
    $untouched = New-TestPadPattern A 0 0 0
    $drawn = New-TestPadPattern B 1 1 1 143
    $a = @($pads | Where-Object { $untouched.IsMatch($_.MainWindowTitle) })[0]
    $b = @($pads | Where-Object { $drawn.IsMatch($_.MainWindowTitle) })[0]
    if(!$b) { throw 'B did not complete exactly one trace' }
    Write-Output 'PASS | B received all 143 drag moves, a click and a wheel step'
    if(!$a) {throw 'Unexpected activity on A. Check the input source and repeat without touching A.'}
    Write-Output 'PASS | A counters untouched'
    [void]$a.CloseMainWindow()
    Wait-PanelTest { @(Get-TestPads).Count -eq 0 -and (Find-PanelElement 'TryBtn').Current.IsEnabled } "both pads close and panel recovers"

    # Only the panel's own newly created practice pads are eligible. The SDK
    # example also checks the practice flag before issuing any movement.
    Invoke-PanelButton MoreMice
    Wait-PanelTest { (Find-PanelElement 'LinkBtn').Current.IsEnabled } "independent mice page opens from home"
    $names = @()
    foreach ($n in 1,2) {
        Invoke-PanelButton LinkBtn
        Wait-PanelTest {
            @(Get-TestPads).Count -eq $n -and (Find-PanelElement 'LinkBtn').Current.IsEnabled -and
            (Find-PanelElement 'MouseCount').Current.Name -ceq ($ui.ActiveCount -f $n)
        } "independent practice mouse $n starts"
        $endpoint=(Find-PanelElement 'Endpoint').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
        if($endpoint -notmatch '^SickPointer-[a-f0-9]{32}$' -or $names -contains $endpoint) {throw 'Missing or duplicate endpoint'}
        $names += $endpoint
    }
    $example=Join-Path (Split-Path -Parent $exePath) 'sdk\practice.cjs'
    & node $example @names
    if($LASTEXITCODE) {throw 'Published SDK failed'}
    $firstTitle = New-TestPadPattern 1 1 1 2 68
    $secondTitle = New-TestPadPattern 2 1 1 2 68
    Wait-PanelTest {
        $pads = @(Get-TestPads)
        $pads.Count -eq 2 -and
        @($pads | Where-Object { $firstTitle.IsMatch($_.MainWindowTitle) }).Count -eq 1 -and
        @($pads | Where-Object { $secondTitle.IsMatch($_.MainWindowTitle) }).Count -eq 1
    } "both published SDK connections drove their own window"
    $first=@(Get-TestPads | Where-Object { $firstTitle.IsMatch($_.MainWindowTitle) })[0]
    if(!$first -or !$first.CloseMainWindow()){throw 'Independent pad 1 failed to close'}
    Wait-PanelTest {
        @(Get-TestPads).Count -eq 1 -and (Find-PanelElement 'MouseCount').Current.Name -ceq ($ui.ActiveCount -f 1) -and
        (Find-PanelElement 'Endpoint').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq $names[1]
    } "closing the first target keeps the second connection"
    Invoke-PanelButton StopBtn
    Wait-PanelTest { @(Get-TestPads).Count -eq 0 -and !(Find-PanelElement 'Copy').Current.IsEnabled } "stop all closes remaining practice mice"
} finally {
    if(!$panel.HasExited){
        $view=[PointerTestWindow]::Find($panel.Id,$panelTitles)
        if($view){[void]$view.CloseMainWindow()}
        if(!$panel.WaitForExit(8000)) {throw "控制台没有按时退出，PID $($panel.Id)"}
    }
}
if ($panel.ExitCode -ne 0) {throw "Smoke exit $($panel.ExitCode)"}
Write-Output 'PASS | normal exit'
