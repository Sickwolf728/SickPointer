using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SickPointer;
using Wpf = System.Windows.Controls;
using WinForms = System.Windows.Forms;

internal static partial class Checks
{
    static void Screenshot(System.Windows.Window panel, string fileName)
    {
        panel.UpdateLayout();
        var element = (System.Windows.FrameworkElement)panel.Content;
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create($"artifacts/{fileName}.png");
        png.Save(file);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IconDetails { public int Icon, X, Y; public nint Mask, Bits; }
    [DllImport("user32.dll")] static extern bool GetIconInfo(nint handle, out IconDetails info);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint bitmap);
    static System.Drawing.Point Tip(WinForms.Cursor cursor)
    {
        if (!GetIconInfo(cursor.Handle, out var info)) throw new Exception("native cursor unavailable");
        DeleteObject(info.Mask); DeleteObject(info.Bits);
        return new(info.X, info.Y);
    }

    static void TestLibraryPanel(PanelWindow panel, Fixture fx)
    {
        static void Click(Wpf.Button b) => b.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.Button.ClickEvent));
        CursorTheme Listed(Wpf.ListBoxItem box) => (CursorTheme)box.Tag;
        void SelectPack(Func<CursorTheme, bool> condition)
        {
            panel.ThemeList.SelectedItem = panel.ThemeList.Items.Cast<Wpf.ListBoxItem>().First(b => condition(Listed(b)));
            panel.ThemeList.ScrollIntoView(panel.ThemeList.SelectedItem);
            panel.UpdateLayout();
        }
        Wpf.Button Find(Func<CursorItem, bool> condition) =>
            panel.Tiles.Children.OfType<Wpf.Button>().First(b => condition((CursorItem)b.Tag));

        Check(panel.ChooseA.IsEnabled && panel.ChooseB.IsEnabled && panel.PreviewA.Source != null && panel.PreviewB.Source != null,
            "both seat cards render live preview images");
        var current = new CursorLibrary(fx.Store);
        var system = current.Catalog.Themes.First(t => t.Source == PackSource.Registered && t.Entries.Any(e => e.Asset.Animated));
        SelectPack(t => t.Id == system.Id);
        Click(panel.WholePack);
        Check(panel.SelectedA.Text.Contains("自动") && panel.SelectedB.Text.Contains("固定") &&
            fx.Store.Settings().Seats[0].Theme == system.Id && fx.Store.Settings().Seats[1] == CursorChoice.Default(1),
            "whole-scheme button changes A independently and immediately saves");
        Click(panel.ChooseB);
        var button = Find(i => i.Asset.Animated);
        var animated = (CursorItem)button.Tag;
        Click(button);
        panel.SizePicker.SelectedIndex = 2;
        panel.ShowBadge.IsChecked = false;
        panel.ShowBadge.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.CheckBox.ClickEvent));
        var stored = fx.Store.Settings();
        Check(stored.Seats[0] == new CursorChoice(system.Id) &&
            stored.Seats[1] == new CursorChoice(system.Id, animated.Asset.Id, 125, false) &&
            panel.SelectedB.Text.Contains("固定"), "B chooses its own fixed ANI, zoom and label without changing A");
        var before = panel.PreviewB.Source;
        WaitFor(() => panel.PreviewB.Source != before, 1200, "animated B preview");
        Check(panel.PreviewB.Source != before, "live preview animates while the pointer remains stationary");
        Screenshot(panel, "library-assigned");
        SelectPack(t => t.Source == PackSource.All);
        Check(panel.Tiles.Children.Count == current.Catalog.Unique.Count &&
            panel.WholePack.Visibility == System.Windows.Visibility.Collapsed, "all unique PC files selectable individually");
        panel.Filter.Text = "动态";
        Check(panel.Tiles.Children.Count == current.Catalog.Animated, "dynamic-only filter");
        panel.Filter.Text = "This-Does-Not-Exist";
        Check(panel.Tiles.Children.Count == 0 && panel.NoMatches.Visibility == System.Windows.Visibility.Visible,
            "empty search has a visible recovery hint");
        Click(panel.ClearFind);
        Check(panel.Tiles.Children.Count == current.Catalog.Unique.Count, "clear search repopulates the grid");
        if (current.Catalog.Themes.Any(t => t.Id == WindowsTemplates.Id))
        {
            SelectPack(t => t.Id == WindowsTemplates.Id);
            Screenshot(panel, "library-vectors");
        }
        var custom = current.Catalog.Themes.FirstOrDefault(t => t.Source == PackSource.Local &&
            t.Entries.Any(i => i.Role == CursorRole.IBeam && i.Asset.Animated));
        if (custom != null)
        {
            SelectPack(t => t == custom || t.Id == custom.Id);
            Click(panel.WholePack);
            Screenshot(panel, "library-local");
            Check(fx.Store.Settings().Seats[1].Theme == custom.Id, "local scheme selectable in B card");
        }
        var task = panel.Dispatcher.InvokeAsync(() => panel.AddPaths([fx.Sets])).Task.Unwrap();
        WaitFor(() => task.IsCompleted, 5000, "folder import UI");
        task.GetAwaiter().GetResult();
        Check(panel.EditPack.IsVisible && panel.RemovePack.IsVisible && panel.ThemeList.Items.Cast<Wpf.ListBoxItem>()
            .Count(i => Listed(i).Source == PackSource.Imported) == 2 && panel.Navigation.IsEnabled,
            "controller imports multiple folders and exposes edit and remove for user themes");
        SelectPack(t => t.Name == "清风");
        Click(panel.WholePack);
        Screenshot(panel, "library-added");
        var replay = new CursorLibrary(fx.Store);
        var userPack = replay.Theme(1);
        var editor = new ThemeEditor(panel, userPack, replay.Definition(userPack.Id)!, a => a.Builtin ?
            new CursorPainter(0, PointerStyle.Default(0)).Frame(CursorRole.Arrow, false, 96, 0).Image() :
            CursorFile.Open(a.File, 1, true).At(0).Image())
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -16000,
            Top = -16000,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        editor.Show(); editor.UpdateLayout();
        Check(editor.Roles.Count == 17 && editor.Roles[CursorRole.Hand] == userPack.Resolve(null, CursorRole.Hand).Asset.Id &&
            editor.PackName == "清风", "editor opens with 17 current role choices");
        Screenshot(editor, "library-editor");
        editor.Close();

        var fresh = new ThemeEditor(panel, system, null, a => a.Builtin ?
            new CursorPainter(1, PointerStyle.Default(1)).Frame(CursorRole.Arrow, false, 96, 0).Image() :
            CursorFile.Open(a.File, 1, true).At(0).Image())
        {
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Left = -16000,
            Top = -16000,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        fresh.Show(); fresh.UpdateLayout();
        var root = (Wpf.DockPanel)((Wpf.Border)fresh.Content).Child;
        var organizer = (Wpf.StackPanel)root.Children.OfType<Wpf.ScrollViewer>().Single().Content;
        var option = ((Wpf.DockPanel)organizer.Children[(int)CursorRole.Hand]).Children.OfType<Wpf.ComboBox>().Single();
        Check(option.Items.Count > current.Catalog.Unique.Count && fresh.PackName.Length > 0 &&
            fresh.Roles[CursorRole.Arrow] == system.Primary.Asset.Id, "new theme starts with browsed scheme and all library choices");
        var item = option.Items.Cast<object>().First(t => t.ToString()!.StartsWith("Hand.cur  ·  清风"));
        option.SelectedItem = item;
        Check(fresh.Roles[CursorRole.Hand] == userPack.Resolve(null, CursorRole.Hand).Asset.Id,
            "role dropdown assigns a different pack's item by its true content ID");
        Screenshot(fresh, "library-compose");
        fresh.Close();

        var styles = replay.Styles();
        using (var pad = new PracticePad(0, new(-16000, -16000, 430, 480), 0))
        {
            pad.Show(); Pump(40);
            var input = pad.Controls.OfType<WinForms.TextBox>().Single();
            using var real = new PracticeCursor(pad, input, styles[1]);
            var painter = new CursorPainter(0, styles[1]);
            var expected = painter.Frame(CursorRole.Arrow, false, (uint)pad.DeviceDpi, 0);
            Check(Tip(pad.Cursor) == expected.Tip && pad.Cursor != input.Cursor && pad.Cursor != WinForms.Cursors.Default,
                "A pad uses native window-local cursor handles at the selected scaled hotspot");
            real.Apply(CursorRole.Hand);
            Check(Tip(pad.Cursor) == painter.Frame(CursorRole.Hand, false, (uint)pad.DeviceDpi, 0).Tip,
                "A pad native cursor switches to selected hand on its button");
            Check(CursorHitTest.For(input.Handle) == CursorRole.IBeam, "detect native text field class");
        }
        Click(panel.ResetCursor);
        Check(fx.Store.Settings().Seats[1] == CursorChoice.Default(1) && fx.Store.Settings().Seats[0].Theme == system.Id,
            "reset B preserves A's applied scheme");
        panel.DeviceTab.IsChecked = true;
        var first = (Wpf.StackPanel)((Wpf.Border)panel.Columns.Children[0]).Child;
        var shortcut = ((Wpf.DockPanel)first.Children[0]).Children.OfType<Wpf.Button>().First();
        Click(shortcut);
        Check(panel.LibraryTab.IsChecked == true && panel.SeatActionA.Text == "正在设置" && panel.SizePicker.SelectedIndex == 1,
            "device A card shortcut opens the correct seat");
        Click(panel.ResetCursor);
        panel.TrialTab.IsChecked = true;
        Click(panel.TrialChoose);
        Check(panel.LibraryTab.IsChecked == true && fx.Store.Settings().Seats.SequenceEqual(new[] { CursorChoice.Default(0), CursorChoice.Default(1) }),
            "trial shortcut and resetting both seats restore original appearance");
    }
}
