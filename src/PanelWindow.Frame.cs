using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfButton = System.Windows.Controls.Button;

namespace SickPointer;

public partial class PanelWindow
{
    bool folded;
    bool narrow;
    void InitializeFrame()
    {
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * .95);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * .94);
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0 || narrow == (e.NewSize.Width < 930)) return;
            narrow = e.NewSize.Width < 930;
            SetFolded(narrow);
        };
        Loaded += (_, _) => SplitStage.Play();
        StateChanged += (_, _) =>
        {
            bool large = WindowState == WindowState.Maximized;
            Shell.Margin = large ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left +
                SystemParameters.WindowNonClientFrameThickness.Left) : new Thickness(0);
            ZoomGlyph.Data = Geometry.Parse(large ? "M0,3 H8 V11 H0 Z M3,3 V0 H11 V8 H8" : "M0,0 H10 V10 H0 Z");
            if (WindowState == WindowState.Minimized) SplitStage.Finish();
        };
    }
    void ToggleSide(object sender, RoutedEventArgs e) => SetFolded(!folded);
    void SetFolded(bool value)
    {
        folded = value;
        SidebarWidth.Width = new GridLength(folded ? 66 : 216);
        Brand.Visibility = SidePointers.Visibility = HelpLabel.Visibility =
            folded ? Visibility.Collapsed : Visibility.Visible;
        SideToggle.ToolTip = folded ? T("ExpandSidebar") : T("CollapseSidebar");
    }
    void MinimizePanel(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void ZoomPanel(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void ExitPanel(object sender, RoutedEventArgs e) => Close();
    void PlaySplit(object sender, RoutedEventArgs e)
    {
        if (session == null && !busy) SplitStage.Play(true);
    }

    void ShowHelp(object sender, RoutedEventArgs e)
    {
        CancelLearn("");
        var guide = new Window
        {
            Title = T("GuideTitle"),
            Owner = this,
            Width = 560,
            Height = Math.Min(562, ActualHeight),
            MinWidth = 420,
            MinHeight = 325,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background,
            Foreground = Foreground,
            FontFamily = FontFamily,
            ShowInTaskbar = false
        };
        var dock = new DockPanel { Margin = new Thickness(25, 18, 25, 20) };
        var close = new WpfButton
        {
            Content = T("GotIt"),
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)FindResource("Primary"),
            Margin = new Thickness(0, 15, 0, 0)
        };
        close.Click += (_, _) => guide.Close();
        DockPanel.SetDock(close, Dock.Bottom);
        dock.Children.Add(close);
        var content = new StackPanel();
        foreach (var (title, description) in new[]
        {
            (T("TrialTab"), T("GuideTrial")),
            (T("LocalTab"), T("GuideLocal")),
            (T("GuideKeyboardTitle"), T("GuideKeyboard")),
            (T("DevicesTab"), T("GuideDevices")),
            (T("Appearance"), T("GuideAppearance")),
            (T("EmergencyStop"), T("GuideStop"))
        })
        {
            content.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 6) });
            content.Children.Add(new TextBlock { Text = description, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 0, 14, 14) });
        }
        dock.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = FindResource("LibraryScroll");
        dock.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        guide.Content = dock;
        guide.SourceInitialized += (_, _) => Win.DarkCaption(new System.Windows.Interop.WindowInteropHelper(guide).Handle);
        guide.ShowDialog();
    }
}
