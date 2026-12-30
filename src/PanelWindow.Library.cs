using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfButton = System.Windows.Controls.Button;
using WpfImage = System.Windows.Controls.Image;
using WpfColor = System.Windows.Media.Color;

namespace SickPointer;

public partial class PanelWindow
{
    readonly CursorLibrary pointers;
    readonly Dictionary<int, WpfButton> seatButtons = [];
    readonly DispatcherTimer previews = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly CursorPainter?[] samples = new CursorPainter?[3];
    readonly Dictionary<(string, int), BitmapSource> thumbnails = [];
    readonly Dictionary<CursorFrame, BitmapSource> previewFrames = new(ReferenceEqualityComparer.Instance);
    CursorPainter? hoverSample;
    WpfImage? hoverIcon;
    long hoverTime;
    int editing;
    bool changing;
    CancellationTokenSource? libraryWork;
    CursorTheme? Browsing => (ThemeList.SelectedItem as ListBoxItem)?.Tag as CursorTheme;
    string Letter => Seat.Name(editing);
    sealed record SeatOption(int Id)
    {
        public override string ToString() => Seat.Title(Id);
    }
    Brush Accent(int seat)
    {
        if (seat is 0 or 1) return (Brush)FindResource(seat == 0 ? "Mint" : "Orange");
        var color = CursorSprite.Accent(seat);
        return new SolidColorBrush(WpfColor.FromRgb(color.R, color.G, color.B));
    }
    static SolidColorBrush Color(string hex) => new((WpfColor)ColorConverter.ConvertFromString(hex));
    void InitializeLibrary()
    {
        ExtraPicker.DropDownClosed += (_, _) =>
        {
            if (!changing && ExtraPicker.SelectedItem is SeatOption option && option.Id != editing)
                ChooseSeat(ChooseExtra, new RoutedEventArgs());
        };
        SizePicker.ItemsSource = CursorChoice.Sizes.Select(n => n + "%").ToArray();
        previews.Tick += (_, _) => AnimatePreviews();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) previews.Stop();
            else if (Library.IsVisible && samples.Any(s => s?.Animated == true)) previews.Start();
        };
        RefreshSelections();
    }
    static CursorPainter Sample(int seat, CursorAsset asset, bool badge = false, int percent = 100) =>
        new(seat, new(asset.File, [], percent, badge));

    BitmapSource Thumbnail(CursorAsset asset, int seat = 0)
    {
        var key = (asset.Id, asset.Builtin ? seat : 0);
        if (thumbnails.TryGetValue(key, out var source)) return source;
        try
        {
            var frame = asset.Builtin ? Sample(seat, asset, true).Frame(CursorRole.Arrow, false, 144, 0) :
                CursorFile.Open(asset.File, 1.5, true).At(0);
            return thumbnails[key] = frame.Image();
        }
        catch (Exception e) when (CursorStore.Expected(e))
        {
            return new CursorPainter(seat, PointerStyle.Default(seat)).Frame(CursorRole.Arrow, false, 96, 0).Image();
        }
    }
    void ShowFrame(WpfImage destination, CursorFrame frame)
    {
        if (!previewFrames.TryGetValue(frame, out var image))
        {
            if (previewFrames.Count > 128) previewFrames.Clear();
            image = previewFrames[frame] = frame.Image();
        }
        if (destination.Source != image) destination.Source = image;
    }
    void AnimatePreviews()
    {
        if (!Library.IsVisible || WindowState == WindowState.Minimized) { previews.Stop(); return; }
        long now = Environment.TickCount64;
        for (int seat = 0; seat < samples.Length; seat++)
            if (samples[seat] is { } sample && sample.Animated)
                ShowFrame(seat switch { 0 => PreviewA, 1 => PreviewB, _ => PreviewExtra }, sample.Frame(CursorRole.Arrow, false, 144, now));
        if (hoverSample != null && hoverIcon != null)
            ShowFrame(hoverIcon, hoverSample.Frame(CursorRole.Arrow, false, 144, now - hoverTime));
        if (hoverSample == null && samples.All(s => s?.Animated != true)) previews.Stop();
    }

    void RefreshSelections()
    {
        changing = true;
        try
        {
            previewFrames.Clear();
            int extra = editing is 0 or 1 ? (ExtraPicker.SelectedItem as SeatOption)?.Id ?? Seat.FirstLocal : editing;
            // A target may close while its appearance is being edited.
            // Keep that number selected so the preview and saved mouse agree.
            var local = links.Keys.Append(NextLocal());
            if (editing <= Seat.FirstLocal) local = local.Append(editing);
            var ids = config.Extra.Keys.Concat(local.Distinct().OrderDescending()).ToArray();
            if (!ids.Contains(extra)) extra = Seat.FirstLocal;
            if (!ExtraPicker.Items.Cast<SeatOption>().Select(o => o.Id).SequenceEqual(ids))
                ExtraPicker.ItemsSource = ids.Select(i => new SeatOption(i)).ToArray();
            ExtraPicker.SelectedIndex = Array.IndexOf(ids, extra);
            ChooseExtra.Tag = extra;
            for (int index = 0; index < 3; ++index)
            {
                int seat = index < 2 ? index : extra;
                var choice = pointers[seat];
                var pack = pointers.Theme(seat);
                var item = pointers.Selected(seat);
                var label = index switch { 0 => SelectedA, 1 => SelectedB, _ => SelectedExtra };
                string name = ChoiceName(seat);
                label.Text = name + (choice.Fixed == null ? T("AutoSuffix") : T("FixedSuffix"));
                label.ToolTip = $"{pack.Name} / {item.Asset.Name}   {choice.Percent}%";
                var style = pointers.Style(seat);
                var painter = samples[index] = new(seat, style);
                var frame = painter.Frame(CursorRole.Arrow, false, 144, 0);
                var sample = index switch { 0 => PreviewA, 1 => PreviewB, _ => PreviewExtra };
                ShowFrame(sample, frame);
                sample.Width = sample.Height = Math.Min(52, 43 * choice.Percent / 100d);
                var active = index switch { 0 => ActiveA, 1 => ActiveB, _ => ActiveExtra };
                active.BorderBrush = seat == editing ? Accent(seat) : Color("#424242");
                active.Background = seat != editing ? Color("#2B2B2B") : Color(index switch { 0 => "#25322F", 1 => "#372E2A", _ => "#2F303D" });
                if (index == 2) continue;
                (seat == 0 ? SideImageA : SideImageB).Source = sample.Source;
                (seat == 0 ? SideNameA : SideNameB).Text = name;
                SplitStage.SetStyle(seat, style);
                (seat == 0 ? SeatActionA : SeatActionB).Text = seat == editing ? T("Editing") : T("SelectEdit");
            }
            foreach (var (seat, button) in seatButtons)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var image = seat switch
                {
                    0 => PreviewA.Source, 1 => PreviewB.Source,
                    _ => Thumbnail(pointers.Selected(seat).Asset, seat)
                };
                row.Children.Add(new WpfImage { Source = image, Width = 23, Height = 23 });
                row.Children.Add(new TextBlock
                {
                    Text = ChoiceName(seat), Margin = new Thickness(5, 0, 5, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = seat > 1 ? 96 : 130,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 12
                });
                row.Children.Add(new TextBlock { Text = T("Change"), Foreground = Accent(seat), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                button.Content = row;
            }
            var current = pointers[editing];
            SizeLabel.Text = T("SeatSize", Letter);
            SizeLabel.Foreground = Accent(editing);
            SizePicker.SelectedIndex = Array.IndexOf(CursorChoice.Sizes, current.Percent);
            ShowBadge.Content = T("ShowBadge", Letter);
            ShowBadge.IsChecked = current.Badge;
            ShowBadge.IsEnabled = !pointers.Selected(editing).Asset.Invisible;
            ShowBadge.ToolTip = ShowBadge.IsEnabled ? T("BadgeHint") : T("BadgeRequired");
            WholePack.Background = Accent(editing);
            if (Library.IsVisible && samples.Any(s => s?.Animated == true)) previews.Start();
        }
        finally { changing = false; }
    }

    string ChoiceName(int seat)
    {
        var item = pointers.Selected(seat);
        var pack = pointers.Theme(seat);
        if (pointers[seat].Fixed == null) return pack.Name;
        return item.Role == null ? item.Label : $"{pack.Name} · {item.Label}";
    }
    void ExtraSelected(object sender, SelectionChangedEventArgs e)
    {
        if (changing || ExtraPicker.SelectedItem is not SeatOption option) return;
        ChooseExtra.Tag = option.Id;
        ChooseSeat(ChooseExtra, e);
    }
    void ShowPointerLibrary(object sender, RoutedEventArgs e)
    {
        if (session != null || busy || libraryWork != null) return;
        if (sender is WpfButton { Tag: int seat }) editing = seat;
        else if (sender is WpfButton { Tag: string index }) editing = int.Parse(index);
        if (LibraryTab.IsChecked == true) OpenBrowser();
        else LibraryTab.IsChecked = true;
    }
    void ChooseSeat(object sender, RoutedEventArgs e)
    {
        editing = Convert.ToInt32(((WpfButton)sender).Tag);
        RefreshSelections();
        FillTiles(false);
        Notice(T("EditingSeat", Letter));
    }

    void OpenBrowser(string? focus = null)
    {
        RefreshSelections();
        focus ??= pointers[editing].Theme == "sick" ? "current" : pointers[editing].Theme;
        changing = true;
        try
        {
            Filter.Text = "";
            ThemeList.Items.Clear();
            var packs = pointers.Catalog.Themes.Where(t => t.Entries.Count > 0)
                .OrderBy(t => t.Source switch
                {
                    PackSource.All => 0,
                    PackSource.Imported => 1,
                    PackSource.Current => 2,
                    PackSource.Local when t.Entries.Any(a => a.Role == CursorRole.Arrow) && t.Entries.Any(a => a.Role == CursorRole.SizeNESW)
                        && t.Id != WindowsTemplates.Id && !t.Name.StartsWith("Windows ") => 3,
                    PackSource.Builtin => 4,
                    PackSource.Local when t.Name.StartsWith("Windows ") => 5,
                    PackSource.Registered => 6,
                    _ => 7
                });
            foreach (var pack in packs)
            {
                var row = new DockPanel();
                var count = new TextBlock
                {
                    Text = pack.Entries.Count.ToString(),
                    Foreground = (Brush)FindResource("Muted"),
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 12,
                    Margin = new Thickness(4, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                if (pack.Source == PackSource.All)
                    row.Children.Add(new TextBlock { Text = "▦", Width = 27, Foreground = (Brush)FindResource("Mint"), FontSize = 18 });
                else row.Children.Add(new WpfImage { Source = Thumbnail(pack.Primary.Asset), Width = 21, Height = 21, Margin = new Thickness(0, 0, 6, 0) });
                var name = new TextBlock { Text = pack.Name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                if (pack.Source == PackSource.Imported) name.Foreground = (Brush)FindResource("Mint");
                row.Children.Add(name);
                var entry = new ListBoxItem { Content = row, Tag = pack, ToolTip = pack.Name + (pack.Source == PackSource.Imported ? T("CustomSuffix") : "") };
                System.Windows.Automation.AutomationProperties.SetName(entry, pack.Name);
                ThemeList.Items.Add(entry);
                if (pack.Id == focus) ThemeList.SelectedItem = entry;
            }
            if (ThemeList.SelectedItem == null) ThemeList.SelectedIndex = 0;
            ThemeList.ScrollIntoView(ThemeList.SelectedItem);
        }
        finally { changing = false; }
        FillTiles(true);
        if (samples.Any(s => s?.Animated == true)) previews.Start();
    }
    void BrowseTheme(object sender, SelectionChangedEventArgs e)
    {
        if (changing || Browsing == null) return;
        changing = true;
        Filter.Clear();
        changing = false;
        FillTiles(true);
        Notice(T("BrowsingScheme", Browsing.Name, Letter));
    }
    void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (!changing && Tiles != null) FillTiles(true);
    }
    void ClearSearch(object sender, RoutedEventArgs e) { Filter.Clear(); Filter.Focus(); }

    void FillTiles(bool scroll)
    {
        if (Browsing is not { } pack) return;
        hoverSample = null;
        hoverIcon = null;
        var choice = pointers[editing];
        bool current = pack.Id == choice.Theme;
        WholePack.Visibility = pack.Source is PackSource.All or PackSource.Builtin ? Visibility.Collapsed : Visibility.Visible;
        WholePack.Content = current && choice.Fixed == null ? T("SchemeActive", Letter) : T("ApplyScheme", Letter);
        WholePack.ToolTip = T("SchemeHint");
        EditPack.Visibility = RemovePack.Visibility = pack.Source == PackSource.Imported ? Visibility.Visible : Visibility.Collapsed;
        string search = Filter.Text.Trim();
        SearchHint.Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchHint.Text = pack.Source == PackSource.All ? T("SearchAll") : T("SearchScheme");
        ClearFind.Visibility = search.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool Match(string s) => s.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        var hit = pack.Source == PackSource.All && search.Length > 0
            ? pointers.Catalog.Themes.Where(t => t.Source != PackSource.All)
                .SelectMany(t => t.Entries.Where(i => Match(t.Name) || Match(i.Label))).Select(i => i.Asset.Id).ToHashSet()
            : null;
        Tiles.Children.Clear();
        foreach (var item in pack.Entries)
        {
            var asset = item.Asset;
            if (search.Length != 0 && !Match(item.Label) && !Match(asset.Name) && hit?.Contains(asset.Id) != true &&
                !(asset.Animated && Match(T("Animated")))) continue;
            bool selected = choice.Fixed != null && choice.Fixed == asset.Id;
            Tiles.Children.Add(Tile(pack, item, selected));
        }
        NoMatches.Visibility = Tiles.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (scroll) TileScroll.ScrollToTop();
    }

    WpfButton Tile(CursorTheme pack, CursorItem item, bool selected)
    {
        var asset = item.Asset;
        var image = new WpfImage { Source = Thumbnail(asset, editing), Width = 36, Height = 36, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        var grid = new Grid { Width = 79, Height = 63 };
        grid.Children.Add(image);
        grid.Children.Add(new TextBlock
        {
            Text = asset.Invisible ? T("Invisible") : item.Label,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Bottom,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(4, 0, 4, 4),
            Foreground = selected ? Accent(editing) : Color("#DEDEDE")
        });
        if (asset.Animated || selected)
            grid.Children.Add(new TextBlock
            {
                Text = selected ? Letter : "▶",
                FontSize = selected ? 12 : 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = selected ? Accent(editing) : Color("#A0A0A0"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 5, 0)
            });
        var border = new Border
        {
            Child = grid,
            Background = Color(selected ? (editing == 0 ? "#263E38" : "#41332C") : "#212121"),
            BorderBrush = selected ? Accent(editing) : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6)
        };
        var tile = new WpfButton
        {
            Content = border,
            Tag = item,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            Margin = new Thickness(1, 2, 1, 2),
            ToolTip = asset.Name + "   ·   " + (asset.Animated ? T("Animated") : T("Static")) + (asset.Invisible ? T("InvisibleHint") : "") + T("FixHint", Letter)
        };
        System.Windows.Automation.AutomationProperties.SetName(tile, item.Label + " " + asset.Name);
        tile.Click += (_, _) => SaveChoice(pointers[editing] with { Theme = pack.Id, Fixed = asset.Id }, T("FixedTo", item.Label, Letter));
        tile.MouseEnter += (_, _) =>
        {
            if (!asset.Animated) return;
            hoverIcon = image;
            hoverTime = Environment.TickCount64;
            hoverSample = Sample(editing, asset);
            previews.Start();
        };
        tile.MouseLeave += (_, _) =>
        {
            if (hoverIcon != image) return;
            hoverSample = null;
            hoverIcon = null;
            image.Source = Thumbnail(asset, editing);
        };
        return tile;
    }
    void SaveChoice(CursorChoice choice, string message)
    {
        if (changing || libraryWork != null || busy || session != null) return;
        try
        {
            pointers.Select(editing, choice);
            if (links.TryGetValue(editing, out var link)) link.Session.RefreshStyle(editing);
            Notice(message + T("SavedSuffix"));
        }
        catch (Exception ex) when (CursorStore.Expected(ex)) { Notice(T("SaveFailed")); }
        RefreshSelections();
        FillTiles(false);
    }
    void ApplyTheme(object sender, RoutedEventArgs e)
    {
        if (Browsing is { } pack) SaveChoice(pointers[editing] with { Theme = pack.Id, Fixed = null }, T("AppliedTo", Letter, pack.Name));
    }
    void BadgeChanged(object sender, RoutedEventArgs e) =>
        SaveChoice(pointers[editing] with { Badge = ShowBadge.IsChecked == true }, T("BadgeUpdated", Letter));
    void SizeChangedByUser(object sender, SelectionChangedEventArgs e)
    {
        if (changing || SizePicker.SelectedIndex < 0) return;
        int percent = CursorChoice.Sizes[SizePicker.SelectedIndex];
        SaveChoice(pointers[editing] with { Percent = percent }, T("SizeUpdated", Letter, percent));
    }
    void ResetAppearance(object sender, RoutedEventArgs e)
    {
        SaveChoice(CursorChoice.Default(editing), T("DefaultRestored", Letter));
        OpenBrowser("sick");
    }
}
