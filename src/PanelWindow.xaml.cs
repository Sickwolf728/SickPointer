using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SickPointer;

internal sealed class Choice
{
    internal WindowTarget? Target { get; init; }
    public override string ToString() => Target?.ToString() ?? T("NewPad");
}

public partial class PanelWindow : Window
{
    readonly Bindings config;
    readonly Func<List<PhysicalDevice>> enumerate;
    readonly bool saveSettings;
    readonly Dictionary<int, System.Windows.Controls.Button> slots = [];
    readonly Dictionary<int, ComboBox> targets = [];
    readonly HashSet<nint> surfaces = [];
    readonly DispatcherTimer feedback = new() { Interval = TimeSpan.FromMilliseconds(150) };
    List<PhysicalDevice> devices = [];
    int learning = -1;
    long since;
    nint hwnd;
    const int StopId = 0x4B1;
    bool hotkey, busy, closing;
    int startup;
    Session? session;
    PracticeWindows? practice;
    nint movingMouse;
    int movement;
    long until;

    public PanelWindow() : this(Bindings.Load(), RawDevices.List, true, languagePreference: new(CursorStore.UserDirectory)) { }
    internal PanelWindow(Bindings bindings, Func<List<PhysicalDevice>> enumerate, bool persist, CursorStore? cursorStore = null,
        LanguagePreference? languagePreference = null)
    {
        store = cursorStore ?? new CursorStore(persist ? CursorStore.UserDirectory : null);
        pointers = new(store);
        config = bindings;
        this.enumerate = enumerate;
        saveSettings = persist;
        InitializeComponent();
        InitializeLanguages(languagePreference);
        Speed.Value = config.Speed;
        KeyPointer.IsChecked = config.KeyPointerB;
        foreach (var seat in config.Seats) BuildSeat(seat);
        InitializeLibrary();
        InitializeFrame();
        SetDefaults();
        SourceInitialized += Ready;
        feedback.Tick += (_, _) =>
        {
            UpdateLinkStatus();
            if (learning >= 0 && Environment.TickCount64 - since > 10000) CancelLearn(T("PairTimeout"));
            else if (session != null && Environment.TickCount64 > until) Info.Text = session.Status;
        };
        Deactivated += (_, _) => { EndKeys(); if (learning >= 0) CancelLearn(T("PairFocusLost")); };
        PreviewKeyUp += (_, e) => ControlKey(e, true);
        PreviewMouseDown += (_, e) => { if (!ControlKeys.IsMouseOver) EndKeys(); };
        Closing += (_, _) =>
        {
            closing = true;
            libraryWork?.Cancel();
            previews.Stop();
            SplitStage.Finish();
            feedback.Stop();
            Halt("");
        };
        PreviewKeyDown += (_, e) =>
        {
            if (ControlKey(e, false)) return;
            if (libraryWork != null && e.Key == System.Windows.Input.Key.Escape)
            { libraryWork.Cancel(); e.Handled = true; return; }
            if (e.Key == System.Windows.Input.Key.Escape && (session != null || busy || learning >= 0))
            {
                if (learning >= 0) CancelLearn(T("PairCanceled"));
                else StopGroup(T("Stopped"));
                e.Handled = true;
            }
            else if (learning >= 0) e.Handled = true;
        };
    }
    void Ready(object? sender, EventArgs args)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)?.AddHook(Receive);
        UpdateDevices();
        Notice(pointers.Recovery ? T("ConfigRecovery") :
            pointers.Fallback ? T("CursorFallback") : T("TrialNotice"));
    }

    void BuildSeat(int seat)
    {
        var column = new StackPanel();
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(4, 0, 4, 10), Child = column, Tag = seat };
        Columns.Children.Insert(config.Seats.TakeWhile(id => id < seat).Count(), card);
        var heading = new DockPanel { Margin = new Thickness(0, 6, 0, 22) };
        column.Children.Add(heading);
        var picker = seatButtons[seat] = new System.Windows.Controls.Button
        {
            Padding = new Thickness(7, 3, 9, 3),
            Tag = seat,
            ToolTip = T("ChangeSeat", Seat.Name(seat))
        };
        if (seat > 1)
        {
            var remove = new System.Windows.Controls.Button
            {
                Content = "×", ToolTip = T("RemoveSeat", Seat.Name(seat)), Width = 30, Height = 30,
                Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(0)
            };
            DockPanel.SetDock(remove, Dock.Right);
            remove.Click += (_, _) => RemoveDevice(seat, card);
            heading.Children.Add(remove);
        }
        DockPanel.SetDock(picker, Dock.Right);
        picker.Click += ShowPointerLibrary;
        heading.Children.Add(picker);
        heading.Children.Add(new TextBlock
        {
            Text = seat switch { 0 => T("PrimaryTitle"), 1 => T("SecondaryTitle"), _ => T("MouseTitle", Seat.Name(seat)) },
            FontSize = 17,
            FontWeight = FontWeights.Bold,
            Foreground = Accent(seat),
            VerticalAlignment = VerticalAlignment.Center
        });
        for (int i = 0; i < 2; i++)
        {
            int idx = seat * 2 + i;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 15) };
            var label = new TextBlock { Text = i == 0 ? T("Mouse") : T("Keyboard"), Width = 79, VerticalAlignment = VerticalAlignment.Center };
            var clear = new System.Windows.Controls.Button { Content = "×", FontSize = 16, ToolTip = T("Unpair"), Margin = new Thickness(8, 0, 0, 0), Width = 34, Height = 34, Padding = new Thickness(0) };
            clear.Click += (_, _) => { CancelLearn(""); config[idx] = null; SaveConfig(T("Unpaired")); UpdateDevices(); };
            DockPanel.SetDock(clear, Dock.Right);
            var bind = new System.Windows.Controls.Button { Padding = new Thickness(5, 13, 5, 13) };
            bind.Click += (_, _) => Learn(idx);
            slots[idx] = bind;
            row.Children.Add(label); row.Children.Add(clear); row.Children.Add(bind); column.Children.Add(row);
        }
        column.Children.Add(new TextBlock { Text = T("Target"), Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 6) });
        targets[seat] = new ComboBox { Style = (Style)FindResource("PointerDropdown"), Height = 42 };
        column.Children.Add(targets[seat]);
    }
    void AddDeviceClick(object sender, RoutedEventArgs e)
    {
        if (session != null || busy) return;
        CancelLearn("");
        int seat = config.Add();
        BuildSeat(seat);
        LoadWindows();
        UpdateDevices();
        RefreshSelections();
        var card = Columns.Children.OfType<Border>().First(b => (int)b.Tag == seat);
        card.UpdateLayout();
        card.BringIntoView();
        SaveConfig(T("DeviceAdded", Seat.Name(seat)));
    }
    void RemoveDevice(int seat, Border card)
    {
        if (session != null || busy || seat < 2) return;
        CancelLearn("");
        if (!config.Extra.Remove(seat)) return;
        if (editing == seat) editing = 0;
        Columns.Children.Remove(card);
        targets.Remove(seat);
        seatButtons.Remove(seat);
        slots.Remove(2 * seat);
        slots.Remove(2 * seat + 1);
        UpdateDevices();
        RefreshSelections();
        SaveConfig(T("DeviceRemoved", Seat.Name(seat)));
    }
    void SetDefaults()
    {
        foreach (var c in targets.Values.Append(ApiWindow)) { c.ItemsSource = new[] { new Choice() }; c.SelectedIndex = 0; }
    }
    void SaveConfig(string hint)
    {
        Notice(!saveSettings || config.Save() ? hint : T("ConfigUnsaved"));
    }
    void UpdateDevices()
    {
        devices = enumerate();
        foreach (int i in slots.Keys)
        {
            var dev = config.Lookup(i, devices);
            slots[i].Content = learning == i ? (i % 2 == 0 ? T("MoveNow") : T("PressSpaceNow"))
                : dev?.Label ?? (config[i] == null ? (i % 2 == 0 ? T("MoveToPair") : T("SpaceToPair")) : T("DeviceOffline"));
            slots[i].Foreground = learning == i ? (Brush)FindResource("Mint") : dev != null ? Brushes.White : (Brush)FindResource("Muted");
        }
        slots[2].IsEnabled = !config.KeyPointerB;
        PairBtn.Content = config.Extra.Count == 0 ? T("StartPair") : T("StartMice", targets.Count);
        if (config.KeyPointerB) slots[2].Content = T("UseArrows");
        PairHint.Text = config.KeyPointerB ? T("KeyboardWorkspaceHint")
            : T("WorkspaceHint");
    }
    void KeyMode(object sender, RoutedEventArgs e)
    {
        CancelLearn("");
        config.KeyPointerB = KeyPointer.IsChecked == true;
        UpdateDevices();
        SaveConfig(config.KeyPointerB ? T("PairKeyboardB") : T("PairEach"));
    }
    void Learn(int slot)
    {
        if (busy || session != null) return;
        int previous = learning;
        CancelLearn("");
        if (previous == slot) { Notice(T("Canceled")); return; }
        if (!RawDevices.Learn(hwnd, Bindings.Kind(slot))) { Notice(T("RegistrationError")); return; }
        learning = slot; since = Environment.TickCount64; movement = 0; movingMouse = 0;
        feedback.Start();
        Notice(slot % 2 == 0 ? T("LearnMouse") : T("LearnKeyboard"));
        UpdateDevices();
    }
    void CancelLearn(string why)
    {
        if (learning < 0) return;
        RawDevices.Clear();
        learning = -1;
        if (session == null && links.Count == 0) feedback.Stop();
        UpdateDevices();
        if (why != "") Notice(why);
    }
    void LearnPacket(Packet p)
    {
        if (p.Kind == DeviceKind.Keyboard && !p.IsUp && p.Vk == 27) { CancelLearn(T("PairCanceled")); return; }
        if (learning < 0 || Bindings.Kind(learning) != p.Kind || Environment.TickCount64 - since < 180 || hwnd != Win.GetForegroundWindow()) return;
        if (p.Kind == DeviceKind.Keyboard)
        {
            if (p.IsUp || p.Vk != 32) return;
        }
        else
        {
            if (movingMouse != p.Device) { movingMouse = p.Device; movement = 0; }
            movement += (int)Math.Min(500, Math.Abs((long)p.X) + Math.Abs((long)p.Y));
            if (movement < 32 && (p.Flags & 1) == 0) return;
        }
        var dev = devices.FirstOrDefault(d => d.Handle == p.Device);
        if (dev == null) return;
        if (!config.Assign(learning, dev)) { CancelLearn(T("DeviceTaken")); return; }
        CancelLearn("");
        SaveConfig(T("Paired", dev.Label));
    }
    nint Receive(nint window, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg == Win.Input && (wp & 255) == 0 && learning >= 0 && RawDevices.Read(lp) is { } p) LearnPacket(p);
        if (msg == Win.DeviceChange && learning >= 0) UpdateDevices();
        if (msg == Win.Hotkey && wp == StopId) { Halt(T("EmergencyStopped")); handled = true; }
        if (msg == Win.DisplayChange && hotkey) Halt(T("LayoutChanged"));
        return 0;
    }
    void Notice(string info)
    {
        Info.Text = info;
        until = Environment.TickCount64 + 2800;
    }
    void PageChanged(object sender, RoutedEventArgs e)
    {
        if (Trial == null || Link == null || Library == null) return;
        EndKeys();
        CancelLearn("");
        int i = int.Parse((string)((RadioButton)sender).Tag);
        Trial.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
        Devices.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed;
        Link.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
        Library.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed;
        TitleSuffix.Text = i switch { 1 => T("DevicesTab"), 2 => T("LocalTab"), 3 => T("LibraryTab"), _ => "" };
        if (i == 0) SplitStage.Play();
        else SplitStage.Finish();
        if (i == 3)
        {
            OpenBrowser();
            Notice(T("LibrarySummary", pointers.Catalog.Unique.Count, pointers.Catalog.Animated));
            return;
        }
        previews.Stop();
        if (i == 1) UpdateDevices();
        if (i is 1 or 2) LoadWindows();
        if (i == 2) ShowLinkDetails();
        Notice(i == 0 ? T("TrialNotice") : i == 1 ? T("DevicesNotice") : T("LocalNotice"));
    }
    void RefreshWindows(object sender, RoutedEventArgs e)
    {
        CancelLearn(""); LoadWindows(); UpdateDevices(); Notice(T("Refreshed"));
    }
    void LoadWindows()
    {
        var list = new List<Choice> { new() };
        foreach (var h in Win.TopLevels())
        {
            if ((Win.GetWindowLongPtr(h, -20) & Win.ExToolWindow) != 0) continue;
            var t = WindowTarget.Read(h);
            if (t != null) list.Add(new Choice { Target = t });
        }
        foreach (var c in targets.Values.Append(ApiWindow))
        {
            var old = (c.SelectedItem as Choice)?.Target;
            c.ItemsSource = list;
            c.SelectedItem = list.FirstOrDefault(k => k.Target?.Handle == old?.Handle && k.Target?.Pid == old?.Pid) ?? list[0];
        }
    }
    void EnsureHotkey()
    {
        if (hotkey) return;
        // One F9 registration covers every mouse
        // owned by this panel, including a pending practice-window launch.
        hotkey = Win.RegisterHotKey(hwnd, StopId, 0x4003, 0x78);
        if (!hotkey) throw new InvalidOperationException(T("HotkeyBusy"));
    }
    void Running()
    {
        bool locked = session != null || busy;
        bool active = locked || links.Count != 0;
        if (!active && hotkey) { Win.UnregisterHotKey(hwnd, StopId); hotkey = false; }
        if (closing) return;
        if (libraryWork == null) SidePointers.IsEnabled = HelpButton.IsEnabled = Navigation.IsEnabled = !locked;
        MoreMice.IsEnabled = AddDevice.IsEnabled = Replay.IsEnabled = TrialChoose.IsEnabled = KeyPointer.IsEnabled =
            Columns.IsEnabled = Scan.IsEnabled = Reload.IsEnabled = TryBtn.IsEnabled = PairBtn.IsEnabled =
            ApiWindow.IsEnabled = LinkBtn.IsEnabled = Speed.IsEnabled = !locked;
        StopBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        StopBtn.Content = locked ? T("Stop") : T("StopAll");
        StopBtn.ToolTip = busy ? T("CancelStart") : locked ? T("StopGroup") : T("StopAllLocal");
        Dot.Fill = (Brush)FindResource(active ? "Mint" : "Muted");
        State.Text = session?.Mode switch
        {
            RunMode.Demo => T("Practicing"),
            RunMode.Pair => targets.Count == 2 ? T("TwoUsers") : T("PhysicalCount", targets.Count),
            _ when busy => T("Starting"),
            _ when links.Count > 0 => T("LocalCount", links.Count),
            _ => T("Idle")
        };
        if (links.Count > 0 || session?.Mode == RunMode.Demo || learning >= 0) feedback.Start();
        else feedback.Stop();
        ShowLinkDetails();
    }

    Rect[] LayoutPads(int[] seats, IEnumerable<WindowTarget> external)
    {
        int dpi = Math.Max(96, (int)Win.GetDpiForWindow(hwnd));
        var monitor = Forms.Screen.FromHandle(hwnd);
        var busyRects = new List<Rect>();
        foreach (var t in external.Concat(links.Values.Select(l => l.Target)))
            if (Win.GetWindowRect(t.Handle, out var outer)) busyRects.Add(outer.Bounds);
        bool local = seats[0] < 0;
        if (local && Win.GetWindowRect(hwnd, out var panel)) busyRects.Add(panel.Bounds);
        var screens = Forms.Screen.AllScreens.OrderByDescending(s => s.DeviceName == monitor.DeviceName);
        var result = PracticeWindows.ArrangeScreens(screens.Select(s => s.WorkingArea), dpi, seats.Length, busyRects);
        if (result.Length != 0) return result;
        if (!local) return [];
        // A local pad can be repositioned at any time. Cascade when the
        // display fills up instead of capping the number of open links.
        var area = monitor.WorkingArea;
        int width = Math.Min(area.Width, 400 * dpi / 96), height = Math.Min(area.Height, 460 * dpi / 96);
        int left = area.Right - width - (links.Count * 35 % Math.Max(1, area.Width - width));
        int top = area.Top + (links.Count * 32 % Math.Max(1, area.Height - height));
        return [new Rect(left, top, width, height)];
    }

    async Task Start(RunMode mode)
    {
        if (session != null || busy || libraryWork != null) return;
        bool startedHere = IsActive;
        EndKeys();
        CancelLearn("");
        Dictionary<nint, int> routes = [];
        Dictionary<int, WindowTarget> chosen = [];
        if (mode == RunMode.Pair)
        {
            UpdateDevices();
            if (!config.Resolve(devices, out routes, out var problem)) { Notice(problem); return; }
            foreach (int seat in config.Seats)
                if (targets[seat].SelectedItem is Choice { Target: { } t }) chosen.Add(seat, t);
            if (!ValidateWindows(chosen.Values)) return;
            config.Speed = Speed.Value;
            SaveConfig("");
        }
        int[] seats = mode == RunMode.Demo ? [0, 1] : config.Seats.ToArray();
        int[] empty = seats.Where(s => !chosen.ContainsKey(s)).ToArray();
        int request = ++startup;
        busy = true;
        Running();
        try
        {
            EnsureHotkey();
            if (mode == RunMode.Demo && IsActive) WindowState = WindowState.Minimized;
            if (empty.Length != 0)
            {
                Notice(T("OpeningPad"));
                var opening = practice = new PracticeWindows();
                var pads = await opening.Open(LayoutPads(empty, chosen.Values), empty, mode == RunMode.Demo ? pointers.Style(0) : null);
                if (practice != opening || closing) return;
                for (int i = 0; i < empty.Length; i++) chosen.Add(empty[i], pads[i]);
            }
            if (!ValidateWindows(chosen.Values)) { StopGroup(Info.Text); return; }
            session = new Session(Dispatcher, StopGroup, pointers, surfaces);
            if (mode == RunMode.Demo)
            {
                session.StartDemo(chosen[0], chosen[1]);
                Notice(T("CloseEitherHint"));
            }
            else
            {
                if (startedHere && !IsActive) throw new InvalidOperationException(T("StartFocusLost"));
                session.StartPair(seats.ToDictionary(s => s, s => chosen[s]), routes, config.Speed, config.KeyPointerB, empty.ToHashSet());
                Hide();
                Notice(T("ExitWorkspace"));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (request == startup) StopGroup(ex.Message); }
        finally { if (request == startup) { busy = false; Running(); } }
    }
    bool ValidateWindows(IEnumerable<WindowTarget> windows)
    {
        HashSet<nint> seen = [];
        List<Rect> occupied = [];
        foreach (var target in windows)
        {
            if (!seen.Add(target.Handle)) { Notice(T("DuplicateTarget")); return false; }
            if (!target.Available(out var bounds)) { Notice(T("RefreshTarget")); return false; }
            if (occupied.Any(bounds.IntersectsWith)) { Notice(T("SeparateTargets")); return false; }
            occupied.Add(bounds);
        }
        return true;
    }
    async void BeginTrial(object sender, RoutedEventArgs e) => await Start(RunMode.Demo);
    async void BeginPair(object sender, RoutedEventArgs e) => await Start(RunMode.Pair);
    void StopClick(object sender, RoutedEventArgs e)
    {
        if (session != null || busy) StopGroup(T("Stopped"));
        else Halt(T("AllStopped"));
    }
    internal void Halt(string why)
    {
        CancelLearn("");
        EndKeys();
        foreach (var link in links.Values) link.Dispose();
        links.Clear();
        LinkList.Items.Clear();
        StopGroup(why);
    }
    void StopGroup(string why)
    {
        startup++;
        var previous = session;
        session = null;
        previous?.Dispose();
        practice?.Dispose(); practice = null;
        busy = false;
        Running();
        if (closing) return;
        if (!IsVisible)
        {
            ShowActivated = false;
            Show();
            ShowActivated = true;
        }
        if (WindowState == WindowState.Minimized) Win.ShowWindow(hwnd, 4);
        Notice(why + (!string.IsNullOrEmpty(previous?.Summary) ? "    " + previous.Summary : ""));
    }
}
