using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfButton = System.Windows.Controls.Button;

namespace SickPointer;

internal sealed class ThemeEditor : Window
{
    readonly TextBox title;
    readonly Dictionary<CursorRole, ComboBox> pickers = [];
    sealed record FileChoice(string Label, CursorAsset? Asset, Func<CursorAsset, BitmapSource> Render)
    {
        public BitmapSource? Preview => Asset == null ? null : Render(Asset);
        public override string ToString() => Label;
    }
    internal string PackName => title.Text.Trim();
    internal Dictionary<CursorRole, string> Roles => pickers.ToDictionary(p => p.Key,
        p => ((FileChoice)p.Value.SelectedItem).Asset?.Id ?? "");

    internal ThemeEditor(PanelWindow parent, CursorTheme theme, SavedTheme? saved, Func<CursorAsset, BitmapSource> preview)
    {
        Owner = parent;
        SourceInitialized += (_, _) => Win.DarkCaption(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 665; Height = 575; MinWidth = 500; MinHeight = 340;
        MaxHeight = Math.Max(MinHeight, Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(parent).Handle)
            .WorkingArea.Height / VisualTreeHelper.GetDpi(parent).DpiScaleY - 35);
        FontFamily = parent.FontFamily; FontSize = 14;
        Foreground = parent.Foreground; Background = parent.Background;
        Title = saved == null ? T("CreateScheme") : T("EditMyScheme");
        var root = new DockPanel();
        root.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = parent.FindResource("LibraryScroll");
        Content = new Border { Child = root, Padding = new Thickness(22, 18, 22, 18), Background = Background };
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = T("SchemeName"), Style = (Style)parent.FindResource("Label") });
        string proposed = T("MyScheme");
        for (int i = 2; parent.ThemeNameTaken(null, proposed); i++) proposed = T("MyNumberedScheme", i);
        title = new TextBox
        {
            Text = saved?.Name ?? proposed,
            Padding = new Thickness(8, 6, 8, 6),
            MaxLength = 48,
            Margin = new Thickness(0, 10, 0, 8),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 51, 51)),
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            BorderThickness = new Thickness(0)
        };
        heading.Children.Add(title);
        heading.Children.Add(new TextBlock
        {
            Text = T("SchemeGuide"),
            Style = (Style)parent.FindResource("Hint"),
            Margin = new Thickness(0, 0, 0, 7)
        });
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 13, 0, 0) };
        var cancel = new WpfButton { Content = T("Cancel"), IsCancel = true, Style = (Style)parent.FindResource(typeof(WpfButton)), Margin = new Thickness(0, 0, 9, 0) };
        var save = new WpfButton { Content = T("SaveScheme"), IsDefault = true, Style = (Style)parent.FindResource("Primary") };
        save.Click += (_, _) =>
        {
            if (PackName.Length == 0) { title.Focus(); return; }
            if (parent.ThemeNameTaken(saved?.Id, PackName))
            {
                MessageBox.Show(this, T("DuplicateName"), T("EditScheme"));
                title.Focus(); return;
            }
            DialogResult = true;
        };
        title.TextChanged += (_, _) => save.IsEnabled = PackName.Length > 0;
        controls.Children.Add(cancel); controls.Children.Add(save);
        DockPanel.SetDock(controls, Dock.Bottom);
        root.Children.Add(controls);

        var body = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var options = new List<FileChoice>();
        var sources = parent.EditorCatalog.Themes.Where(t => t.Source != PackSource.All)
            .SelectMany(t => t.Entries.Select(e => (e.Asset.Id, t.Name))).DistinctBy(p => p.Id).ToDictionary(p => p.Id, p => p.Name);
        var inPack = theme.Entries.Select(e => e.Asset.Id).ToHashSet();
        foreach (var asset in theme.Entries.Select(e => e.Asset)
            .Concat(parent.EditorCatalog.Themes[0].Entries.Select(e => e.Asset)).Concat(parent.EditorCatalog.Unique).DistinctBy(a => a.Id))
        {
            string group = inPack.Contains(asset.Id) ? T("ThisScheme") : sources.GetValueOrDefault(asset.Id, T("Local"));
            options.Add(new FileChoice($"{asset.Name}  ·  {group}" + (asset.Animated ? T("AnimatedSuffix") : ""), asset, preview));
        }
        var optional = new List<FileChoice> { new(T("UseNormal"), null, preview) };
        optional.AddRange(options);
        foreach (var role in CursorRoles.All)
        {
            var current = theme.Entries.Find(e => e.Role == role)?.Asset;
            var panel = new DockPanel { Margin = new Thickness(0, 2, 12, 2) };
            var image = new Image { Width = 33, Height = 33, Margin = new Thickness(7, 0, 15, 0) };
            panel.Children.Add(image);
            panel.Children.Add(new TextBlock { Text = role.Label(), Width = 152, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var choices = role == CursorRole.Arrow ? options : optional;
            var box = pickers[role] = new ComboBox
            {
                ItemsSource = choices,
                ItemTemplate = (DataTemplate)parent.FindResource("RoleOption"),
                Height = 38,
                Padding = new Thickness(7, 5, 7, 5),
                Style = (Style)parent.FindResource("PointerDropdown")
            };
            TextSearch.SetTextPath(box, "Label");
            System.Windows.Automation.AutomationProperties.SetName(box, role.Label());
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is FileChoice option) image.Source = option.Asset == null ? null : preview(option.Asset);
            };
            box.SelectedIndex = Math.Max(0, choices.FindIndex(x => x.Asset?.Id == (current ?? (role == CursorRole.Arrow ? theme.Primary.Asset : null))?.Id));
            panel.Children.Add(box);
            body.Children.Add(panel);
        }
        if (saved == null) Loaded += (_, _) => { title.Focus(); title.SelectAll(); };
    }
}
