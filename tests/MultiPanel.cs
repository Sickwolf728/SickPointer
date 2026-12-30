using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using SickPointer;
using WpfButton = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfApplication = System.Windows.Application;
using Panel = SickPointer.PanelWindow;

internal static partial class Checks
{
    static void MultiplePanel()
    {
        var app = new WpfApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var fx = new Fixture();
        var config = new Bindings { MouseA = "A", MouseB = "B" };
        var panel = new Panel(config, () => [], false, fx.Store)
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        panel.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
        var hwnd = new WindowInteropHelper(panel).Handle;
        static void Click(WpfButton b)
        {
            if (!b.IsEnabled) throw new InvalidOperationException("Disabled: " + b.Name);
            b.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
        }
        WpfButton StopButton(int index) => ((DockPanel)((ListBoxItem)panel.LinkList.Items[index]).Content).Children.OfType<WpfButton>().Single();
        void KeyPress(Key key, bool up = false)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(panel), Environment.TickCount, key)
                { RoutedEvent = up ? Keyboard.PreviewKeyUpEvent : Keyboard.PreviewKeyDownEvent };
            panel.RaiseEvent(args);
            if (!args.Handled) throw new Exception("Key control missed " + key);
        }
        List<MotionTarget> targets = [];
        try
        {
            Click(panel.MoreMice);
            Check(panel.ApiTab.IsChecked == true && panel.LinkBtn.IsEnabled && !panel.Copy.IsEnabled, "one-click entry to independent mice from home");
            var names = new List<string>();
            var choices = new List<Choice>();
            for (int i = 0; i < 5; i++)
            {
                var window = new MotionTarget(i);
                targets.Add(window);
                window.Text = $"本地测试窗口 {i + 1}";
                var target = WindowTarget.Read(window.Handle, true)!;
                choices.Add(new Choice { Target = target });
            }
            panel.ApiWindow.ItemsSource = choices;
            for (int i = 0; i < choices.Count; i++)
            {
                panel.ApiWindow.SelectedIndex = i;
                Click(panel.LinkBtn);
                WaitFor(() => panel.LinkBtn.IsEnabled);
                if (panel.LinkList.Items.Count != i + 1) throw new Exception("Open local: " + panel.Info.Text);
                names.Add(panel.Endpoint.Text);
            }
            Check(names.Distinct().Count() == 5 && panel.Navigation.IsEnabled && panel.State.Text.Contains('5'),
                "five live panel links with independent endpoints, navigation and repeated start available");
            panel.LinkList.SelectedIndex = 2;
            Check(panel.Endpoint.Text == names[2] && panel.SelectedMouse.Text.Contains("3"), "selecting a different mouse restores its endpoint");
            Click(panel.LinkBtn);
            Check(panel.Info.Text.Contains("已分配") && panel.LinkList.Items.Count == 5 && panel.Endpoint.Text == names[2],
                "occupied target rejected without resetting the current selection");
            Click(panel.ControlKeys);
            KeyPress(Key.Right); KeyPress(Key.Right, true);
            KeyPress(Key.Space); KeyPress(Key.Space, true);
            WaitFor(() => targets[2].Moves == 1);
            Check(targets.Where((_, i) => i != 2).All(t => t.Moves == 0), "keyboard movement reaches only the selected HWND");
            KeyPress(Key.Escape);
            Check(panel.LinkList.Items.Count == 5 && panel.ControlKeys.Content.ToString() == "键盘控制", "Escape exits keyboard control without stopping other mice");
            // Keep the live pipe capability out of screenshots.
            var endpoint = panel.Endpoint.Text;
            panel.ApiWindow.ItemsSource = new[] { new Choice() };
            panel.ApiWindow.SelectedIndex = 0;
            panel.Endpoint.Text = "SickPointer-••••••••";
            panel.UpdateLayout();
            Screenshot(panel, "multi-links");
            panel.Endpoint.Text = endpoint;
            panel.ApiWindow.ItemsSource = choices;
            panel.ApiWindow.SelectedIndex = 4;
            Click(panel.LinkStyle);
            Check(panel.SizeLabel.Text == "3 大小", "local style shortcut targets current mouse");
            panel.SizePicker.SelectedIndex = 3;
            Check(fx.Store.Settings()[Seat.FirstLocal - 2].Percent == 150 && fx.Store.Settings()[Seat.FirstLocal].Percent == 100,
                "changing one independent pointer leaves the first pointer alone");
            panel.ApiTab.IsChecked = true;
            panel.LinkList.SelectedIndex = 0;
            Click(panel.LinkStyle);
            panel.SizePicker.SelectedIndex = 2;
            Check(panel.SizeLabel.Text == "1 大小" && fx.Store.Settings()[Seat.FirstLocal].Percent == 125 &&
                fx.Store.Settings()[1].Percent == 100, "local and physical pointers have independent styles");
            Screenshot(panel, "multi-styles");
            panel.DeviceTab.IsChecked = true;
            Click(panel.AddDevice); Click(panel.AddDevice);
            config[6] = "D";
            var third = (System.Windows.Controls.StackPanel)((Border)panel.Columns.Children[2]).Child;
            Click((WpfButton)((DockPanel)third.Children[0]).Children[0]);
            Check(config.Seats.SequenceEqual(new[] { 0, 1, 3 }) && config[6] == "D" && panel.Columns.Children.Count == 3,
                "remove C from the panel without reassigning D or interrupting any local mouse");
            Click(panel.AddDevice);
            panel.DeviceScroll.ScrollToBottom();
            Pump(60);
            Screenshot(panel, "multi-devices");
            Check(config.Seats.Count() == 4 && config[4] == null && config[6] == "D", "added seat ready to pair, existing settings intact");
            panel.ApiTab.IsChecked = true;
            panel.LinkList.SelectedIndex = 2;
            Click(StopButton(1));
            Check(panel.LinkList.Items.Count == 4 && panel.Endpoint.Text == names[2], "stop an unselected row without a selection jump");
            targets[0].Close();
            WaitFor(() => panel.LinkList.Items.Count == 3);
            Check(panel.Endpoint.Text == names[2] && panel.SelectedMouse.Text.Contains("3"), "closing one target revokes only its own pointer");
            Click(panel.LinkStyle);
            var options = panel.ExtraPicker.ItemsSource;
            panel.ExtraPicker.SelectedItem = panel.ExtraPicker.Items.Cast<object>().Single(item => item.ToString() == "独立鼠标 5");
            Check(panel.SizeLabel.Text == "5 大小" && panel.ExtraPicker.ItemsSource == options,
                "choosing another style leaves the open list intact");
            targets[4].Close();
            WaitFor(() => panel.LinkList.Items.Count == 2);
            panel.SizePicker.SelectedIndex = 2;
            Check(panel.ExtraPicker.SelectedItem?.ToString() == "独立鼠标 5" && panel.SizeLabel.Text == "5 大小" &&
                fx.Store.Settings()[Seat.FirstLocal - 4].Percent == 125 && fx.Store.Settings()[Seat.FirstLocal - 2].Percent == 150,
                "a target closing during an edit cannot redirect the preview or the saved choice");
            panel.ApiTab.IsChecked = true;
            using (var connection = new PipeClient(names[2]))
            {
                var move = connection.Command("""{"op":"move","x":65,"y":34}""");
                WaitFor(() => move.IsCompleted);
                Check(move.GetAwaiter().GetResult().GetProperty("x").GetInt32() == 65, "retained pipe remains usable after independent stops");
            }
            Win.PostMessage(hwnd, Win.Hotkey, 0x4B1, 0x780003);
            WaitFor(() => panel.LinkList.Items.Count == 0);
            Check(!panel.Copy.IsEnabled && panel.State.Text == "待机" && panel.LinkBtn.IsEnabled, "panel emergency key releases every local mouse and restores UI");
            panel.ApiWindow.ItemsSource = choices;
            panel.ApiWindow.SelectedIndex = 2;
            Click(panel.LinkBtn);
            Check(panel.LinkList.Items.Count == 1 && names.All(n => n != panel.Endpoint.Text), "freed target can be reopened with a fresh capability");
            using (var live = new PipeClient(panel.Endpoint.Text))
            {
                var move = live.Command("""{"op":"move","x":72,"y":23}""");
                WaitFor(() => move.IsCompleted);
                Check(move.GetAwaiter().GetResult().GetProperty("x").GetInt32() == 72,
                    "the replacement connection can move the reopened pointer");
            }
            Click(panel.StopBtn);
            Check(panel.LinkList.Items.Count == 0 && panel.LinkBtn.IsEnabled, "stop-all action cleans up the last local mouse");
        }
        finally
        {
            panel.Close();
            foreach (var target in targets) target.Dispose();
            app.Shutdown();
        }
    }
}
