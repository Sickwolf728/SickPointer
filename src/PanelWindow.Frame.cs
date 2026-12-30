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
        SideToggle.ToolTip = folded ? "展开侧栏" : "收起侧栏";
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
            Title = "SICK Pointer · 使用说明",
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
            Content = "知道了",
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
            ("双指针练习", "点“开始练习”。你在左边按住鼠标画线，B 在右边自动操作。两窗都需要保持可见，关闭任意一个即可结束。"),
            ("独立鼠标", "选择一个窗口，点“＋ 开启鼠标”。可重复添加，每只鼠标有自己的目标和连接名。点行内“停止”只关闭这一只。"),
            ("键盘控制与本机接口", "选中一只鼠标，点“键盘控制”。方向键移动，空格左击，X 右击，PgUp / PgDn 滚动。按 Esc 或切换窗口退出键控。也可把连接名交给信任的本机程序。"),
            ("实体键鼠", "配对 A 和 B，点“＋ 添加鼠标”继续配对更多设备。每只鼠标需选择不同的可见窗口。只有一只鼠标时可用另一把键盘控制 B。"),
            ("更换外观", "在指针库选择 A、B 或右侧下拉框中的其他鼠标。可点单个图案或“整套应用”，也可以添加 CUR、ANI、ZIP 和文件夹。"),
            ("紧急停止", "Ctrl + Alt + F9 停止控制台的全部鼠标。实体键鼠模式还可按 Esc 或 F12 退出。")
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
