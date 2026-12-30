using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using SickPointer;
using WpfButton = System.Windows.Controls.Button;

internal static partial class Checks
{
    static void Languages(bool export)
    {
        var reference = TextCatalog.Load("zh");
        static IEnumerable<string> Slots(string s) => Regex.Matches(s, @"\{\d+(?::[^}]*)?\}").Select(m => m.Value).Order();
        foreach (string code in TextCatalog.Names.Keys)
        {
            var copy = TextCatalog.Load(code);
            Check(copy.Keys.Order().SequenceEqual(reference.Keys.Order()) && copy.Values.All(v => !string.IsNullOrWhiteSpace(v)),
                $"{code} complete language catalog with {reference.Count} entries");
            foreach ((string key, string msg) in copy)
            {
                if (!Slots(reference[key]).SequenceEqual(Slots(msg))) throw new InvalidDataException($"{code} slots in {key}");
                _ = string.Format(msg, 1, 2, 3, 4);
            }
            Check(copy["CursorFilter"].Split('|').Where((_, i) => i % 2 == 1).SequenceEqual(new[] { "*.cur;*.ani;*.zip", "*.cur;*.ani", "*.zip" }),
                $"{code} format strings and import filters");
        }

        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        using var fixture = new Fixture();
        var preferences = new LanguagePreference(fixture.Root);
        Check(!preferences.Save("bad") && preferences.Read() == null && TextCatalog.Resolve("de") == "en",
            "unsupported language rejected and unknown OS language falls back to English");
        File.WriteAllText(Path.Combine(fixture.Root, "language.txt"), "not-a-language");
        Check(preferences.Read() == null && preferences.Save("zh"), "invalid preferences ignored and replaceable");
        TextCatalog.Use(preferences.Read());
        var panel = new PanelWindow(new Bindings(), () => [], false, fixture.Store, preferences)
        {
            ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        panel.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
        static void Click(WpfButton button) => button.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
        try
        {
            panel.Speed.Value = 1.35;
            foreach (var code in new[] { "en", "ja", "ko", "es", "zh" })
            {
                panel.ApiTab.IsChecked = true;
                var old = panel;
                panel.LanguagePicker.SelectedIndex = TextCatalog.Names.Keys.ToList().IndexOf(code) + 1;
                WaitFor(() => app.MainWindow != old, 8000, $"in-place switch to {code}");
                panel = (PanelWindow)app.MainWindow;
                Pump(60);
                var dict = TextCatalog.Load(code);
                Check(!old.IsVisible && panel.IsVisible && TextCatalog.Active == code && preferences.Read() == code &&
                    panel.ApiTab.IsChecked == true && Math.Abs(panel.Speed.Value - 1.35) < .01, $"{code} live panel, selected tab, speed and saved preference");
                Check(panel.Title == dict["WindowTitle"] && panel.LinkBtn.Content.ToString() == dict["StartMouse"] &&
                    AutomationProperties.GetName(panel.LanguagePicker) == dict["Language"] &&
                    panel.ApiWindow.SelectedItem?.ToString() == dict["NewPad"] && CursorRole.Arrow.Label() == dict["NormalSelect"],
                    $"{code} XAML, accessibility names, dynamic controls and cursor roles");
                Screenshot(panel, "local-" + code);
                if (export) CaptureLocalMice(panel, code);
                panel.DeviceTab.IsChecked = true;
                Screenshot(panel, "devices-" + code);
                panel.LibraryTab.IsChecked = true;
                panel.UpdateLayout();
                double right = panel.IndexCursors.TranslatePoint(new System.Windows.Point(panel.IndexCursors.ActualWidth, 0), panel).X;
                double left = panel.SeatControls.TranslatePoint(new System.Windows.Point(0, 0), panel).X;
                Screenshot(panel, "library-" + code);
                Check(right < left, $"{code} library toolbar groups do not overlap ({left - right:0} px gap)");
                panel.TrialTab.IsChecked = true;
                panel.SplitStage.Finish();
                Screenshot(panel, "practice-" + code);
                if (export) ExportAnimation(panel, $"artifacts/preview-{code}.gif");
                Check(AutomationProperties.GetName(panel.TryBtn) == dict["StartPractice"] && panel.PairBtn.Content.ToString() == dict["StartPair"],
                    $"{code} practice and device pages");
            }
            // Keep a real pipe open on a synthetic window while a new language is selected.
            panel.ApiTab.IsChecked = true;
            using var target = new MotionTarget(0);
            panel.ApiWindow.ItemsSource = new[] { new Choice { Target = WindowTarget.Read(target.Handle, true)! } };
            panel.ApiWindow.SelectedIndex = 0;
            Click(panel.LinkBtn);
            WaitFor(() => panel.LinkList.Items.Count == 1);
            string endpoint = panel.Endpoint.Text;
            using var client = new PipeClient(endpoint);
            var press = client.Command("""{"op":"down"}""");
            WaitFor(() => press.IsCompleted);
            Check(press.GetAwaiter().GetResult().GetProperty("buttons").GetInt32() == 1, "client starts a drag before language selection");
            panel.LanguagePicker.SelectedIndex = 2;
            Pump(100);
            Check(app.MainWindow == panel && preferences.Read() == "en" && TextCatalog.Active == "zh" &&
                panel.LinkList.Items.Count == 1 && panel.Endpoint.Text == endpoint && panel.Info.Text.Contains("English"),
                "active session queues preference without replacing its panel or endpoint");
            var drag = client.Command("""{"op":"move","x":65,"y":34}""");
            WaitFor(() => drag.IsCompleted);
            var moved = drag.GetAwaiter().GetResult();
            var release = client.Command("""{"op":"up"}""");
            WaitFor(() => release.IsCompleted);
            Check(moved.GetProperty("buttons").GetInt32() == 1 && moved.GetProperty("x").GetInt32() == 65 &&
                release.GetAwaiter().GetResult().GetProperty("buttons").GetInt32() == 0, "same client completes drag after language selection");
            Click(panel.StopBtn);
            Check(panel.LinkList.Items.Count == 0, "stop still works after changing preference");
            TextCatalog.Use(preferences.Read());
            Check(TextCatalog.Active == "en", "next start reads the queued language");
            Check(preferences.Save(null) && preferences.Read() == null, "system option clears selection");
            TextCatalog.Use(null);
            Check(TextCatalog.Active == TextCatalog.SystemCode, "Windows language detection");
        }
        finally { panel.Close(); }
    }

    static void CaptureLocalMice(PanelWindow panel, string code)
    {
        static void Click(WpfButton button) => button.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
        var windows = new List<MotionTarget>();
        try
        {
            for (int i = 0; i < 5; i++)
            {
                var window = new MotionTarget(i);
                windows.Add(window);
                window.Text = TextCatalog.T("PadCaption", i + 1);
                var target = WindowTarget.Read(window.Handle, true) ?? throw new InvalidOperationException();
                panel.ApiWindow.ItemsSource = new[] { new Choice { Target = target } };
                panel.ApiWindow.SelectedIndex = 0;
                Click(panel.LinkBtn);
                WaitFor(() => panel.LinkList.Items.Count == i + 1);
            }
            panel.LinkList.SelectedIndex = 2;
            panel.ApiWindow.ItemsSource = new[] { new Choice() };
            panel.ApiWindow.SelectedIndex = 0;
            panel.Info.Text = TextCatalog.T("LocalNotice");
            panel.Endpoint.Text = "SickPointer-••••••••";
            Screenshot(panel, "independent-" + code);
        }
        finally
        {
            Click(panel.StopBtn);
            foreach (var window in windows) window.Dispose();
        }
    }
}
