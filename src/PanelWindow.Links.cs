using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WpfButton = System.Windows.Controls.Button;

namespace SickPointer;

public partial class PanelWindow
{
    sealed class LocalMouse(int seat, WindowTarget target, Session session, PracticeWindows? pads) : IDisposable
    {
        internal int Seat => seat;
        internal WindowTarget Target => target;
        internal Session Session => session;
        internal TextBlock Status { get; } = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        public void Dispose() { session.Dispose(); pads?.Dispose(); }
    }

    readonly Dictionary<int, LocalMouse> links = [];
    LocalMouse? controlled;
    LocalMouse? SelectedLink => (LinkList.SelectedItem as ListBoxItem)?.Tag as LocalMouse;
    int NextLocal()
    {
        int seat = Seat.FirstLocal;
        while (links.ContainsKey(seat)) seat--;
        return seat;
    }
    void OpenMice(object sender, RoutedEventArgs e) => ApiTab.IsChecked = true;

    async void BeginLink(object sender, RoutedEventArgs e)
    {
        if (busy || session != null || libraryWork != null || closing) return;
        EndKeys();
        CancelLearn("");
        var target = (ApiWindow.SelectedItem as Choice)?.Target;
        int seat = NextLocal();
        int request = ++startup;
        busy = true;
        Running();
        Session? added = null;
        try
        {
            EnsureHotkey();
            if (target == null)
            {
                Notice("正在打开练习窗口…");
                var opening = practice = new PracticeWindows();
                var pads = await opening.Open(LayoutPads([seat], []), [seat]);
                if (opening != practice || closing) return;
                target = pads[0];
            }
            added = new Session(Dispatcher, reason => StopLink(seat, reason), pointers, surfaces);
            added.StartLink(target, seat, practice: practice != null);
            var link = new LocalMouse(seat, target, added, practice);
            var row = LinkRow(link);
            links.Add(seat, link);
            practice = null;
            added = null;
            LinkList.Items.Add(row);
            LinkList.SelectedItem = row;
            LinkList.ScrollIntoView(row);
            Notice($"已开启鼠标 {Seat.Name(seat)}。可以继续添加，或在下方选择键盘控制。");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (request == startup) Notice(ex.Message); }
        finally
        {
            added?.Dispose();
            // A cancelled pad can finish opening after the user starts
            // another. Only the current request may touch that new session.
            if (request == startup)
            {
                practice?.Dispose();
                practice = null;
                busy = false;
                Running();
            }
        }
    }

    ListBoxItem LinkRow(LocalMouse link)
    {
        var panel = new DockPanel();
        var stop = new WpfButton
        {
            Content = "停止", FontSize = 13, Padding = new Thickness(12, 5, 12, 5),
            Foreground = Color("#FFB6B4"), Background = Color("#512D2D"),
            ToolTip = "只停止" + Seat.Title(link.Seat)
        };
        System.Windows.Automation.AutomationProperties.SetName(stop, "停止" + Seat.Title(link.Seat));
        stop.Click += (_, _) => StopLink(link.Seat, "已停止");
        DockPanel.SetDock(stop, Dock.Right);
        panel.Children.Add(stop);
        link.Status.Foreground = (Brush)FindResource("Muted");
        link.Status.Margin = new Thickness(10, 0, 22, 0);
        DockPanel.SetDock(link.Status, Dock.Right);
        panel.Children.Add(link.Status);
        panel.Children.Add(new TextBlock
        {
            Text = "鼠标 " + Seat.Name(link.Seat), Foreground = Accent(link.Seat), FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, MinWidth = 82, Margin = new Thickness(0, 0, 10, 0)
        });
        panel.Children.Add(new TextBlock
        {
            Text = link.Target.Caption, ToolTip = link.Target.ToString(), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, FontSize = 13
        });
        return new ListBoxItem { Tag = link, Content = panel };
    }

    void MouseSelected(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedLink != controlled) EndKeys();
        ShowLinkDetails();
    }
    void ShowLinkDetails()
    {
        var link = SelectedLink;
        MouseCount.Text = $"已开启 {links.Count} 只";
        EmptyLinks.Visibility = links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectedMouse.Text = link == null ? "本机接口" : Seat.Title(link.Seat) + "    ·    本机接口";
        Endpoint.Text = link?.Session.Endpoint ?? "开启后生成，停止时失效";
        LinkStyle.Tag = link?.Seat;
        LinkStyle.IsEnabled = Copy.IsEnabled = !busy && link != null;
        ControlKeys.Content = controlled == null ? "键盘控制" : "退出键控";
        LinkHint.Text = controlled != null
            ? "保持控制台在前台。方向键移动，空格左击，X 右击，PgUp / PgDn 滚动。Esc 退出键控。"
            : "每只鼠标有独立的连接名，只交给信任的本机程序。目标在前台或被遮挡时会让出控制。";
        UpdateLinkStatus();
    }
    void UpdateLinkStatus()
    {
        if (!Link.IsVisible) return;
        foreach (var link in links.Values) link.Status.Text = link.Session.Status;
        ControlKeys.IsEnabled = !busy && SelectedLink is { Session.Connected: false };
    }
    void StopLink(int seat, string reason)
    {
        if (!links.Remove(seat, out var link)) return;
        if (controlled == link) EndKeys();
        link.Dispose();
        var row = LinkList.Items.Cast<ListBoxItem>().First(i => i.Tag == link);
        int index = LinkList.Items.IndexOf(row);
        LinkList.Items.Remove(row);
        if (LinkList.SelectedIndex < 0 && LinkList.Items.Count != 0)
            LinkList.SelectedIndex = Math.Min(index, LinkList.Items.Count - 1);
        Running();
        Notice($"{Seat.Title(seat)} · {reason}");
    }
    void CopyEndpoint(object sender, RoutedEventArgs e)
    {
        if (SelectedLink is not { } link) return;
        try { Clipboard.SetText(link.Session.Endpoint); Notice($"已复制鼠标 {Seat.Name(link.Seat)} 的连接名"); }
        catch (ExternalException) { Notice("剪贴板忙，请手动复制连接名。"); }
    }

    void ToggleKeys(object sender, RoutedEventArgs e)
    {
        if (controlled != null) { EndKeys(); return; }
        if (busy || SelectedLink is not { } link) return;
        if (!link.Session.BeginKeys(Speed.Value)) { Notice("本机程序正在控制这只鼠标。"); return; }
        controlled = link;
        ControlKeys.Focus();
        ShowLinkDetails();
        Notice($"正在控制鼠标 {Seat.Name(link.Seat)}，按 Esc 退出键控。");
    }
    void EndKeys()
    {
        if (controlled == null) return;
        controlled.Session.EndKeys();
        controlled = null;
        ShowLinkDetails();
        Notice("已退出键盘控制");
    }
    bool ControlKey(KeyEventArgs e, bool up)
    {
        if (controlled?.Session.Keys is not { } keys) return false;
        if (e.Key is Key.Escape or Key.Tab)
        {
            EndKeys();
            e.Handled = e.Key == Key.Escape;
            return true;
        }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Space or Key.X or Key.PageUp or Key.PageDown))
            return false;
        if (up || Keyboard.Modifiers == ModifierKeys.None) keys.Accept(KeyInterop.VirtualKeyFromKey(e.Key), up);
        e.Handled = true;
        return true;
    }
}
