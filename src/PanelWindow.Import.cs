using System.Windows;
using Microsoft.Win32;

namespace SickPointer;

public partial class PanelWindow
{
    internal CursorCatalog EditorCatalog => pointers.Catalog;
    internal bool ThemeNameTaken(string? id, string name) => pointers.Catalog.Themes.Any(t =>
        t.Id != id && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase));
    void LibraryDrag(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && libraryWork == null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    async void LibraryDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await AddPaths(paths);
    }
    async void AddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "多选指针组成一套，或选择 ZIP",
            Filter = "指针和压缩包|*.cur;*.ani;*.zip|指针文件|*.cur;*.ani|ZIP 压缩包|*.zip",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) await AddPaths(dialog.FileNames);
    }
    async void AddFolders(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择指针方案文件夹，可多选", Multiselect = true };
        if (dialog.ShowDialog(this) == true) await AddPaths(dialog.FolderNames);
    }

    void LibraryBusy(bool value)
    {
        SidePointers.IsEnabled = HelpButton.IsEnabled = ChooseA.IsEnabled = ChooseB.IsEnabled = ActiveExtra.IsEnabled = Navigation.IsEnabled = Browser.IsEnabled = SeatControls.IsEnabled = NewPack.IsEnabled =
            ImportFiles.IsEnabled = ImportFolders.IsEnabled = !value;
        IndexCursors.Content = value ? "取消" : "扫描本机";
    }
    internal async Task AddPaths(string[] paths)
    {
        if (libraryWork != null || session != null || busy) return;
        using var work = libraryWork = new CancellationTokenSource();
        LibraryBusy(true);
        Notice("正在检查指针文件…");
        try
        {
            var import = await Task.Run(() => pointers.Prepare(paths, work.Token), work.Token);
            if (closing) return;
            work.Token.ThrowIfCancellationRequested();
            pointers.Import(import);
            thumbnails.Clear();
            OpenBrowser(import.Packs[0].Id);
            Notice($"已保存 {import.Packs.Count} 套、{import.Packs.Sum(t => t.Files.Count)} 个指针" +
                (import.Skipped > 0 ? $"，跳过 {import.Skipped} 个不可用文件" : "") + "。点选图案或应用整套。");
        }
        catch (OperationCanceledException) { Notice("已取消添加"); }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice(ex is InvalidDataException or InvalidOperationException ? ex.Message : "无法添加方案，请检查文件和指针库目录。"); }
        finally { libraryWork = null; LibraryBusy(false); }
    }

    async void ScanComputer(object sender, RoutedEventArgs e)
    {
        if (libraryWork != null) { libraryWork.Cancel(); return; }
        if (session != null || busy) return;
        string? pack = Browsing?.Id;
        using var work = libraryWork = new CancellationTokenSource();
        LibraryBusy(true);
        Notice("正在扫描本机磁盘中的 .cur 和 .ani 文件…");
        var progress = new Progress<int>(n =>
        {
            if (work == libraryWork) Notice($"正在扫描本机，找到 {n} 个文件。按 Esc 取消。");
        });
        try
        {
            var files = await Task.Run(() => CursorDiscovery.Scan(work.Token, progress), work.Token);
            if (closing) return;
            work.Token.ThrowIfCancellationRequested();
            pointers.Refresh(files);
            thumbnails.Clear();
            OpenBrowser(pack);
            var lib = pointers.Catalog;
            Notice($"已更新，共 {lib.Unique.Count} 个不同指针，含 {lib.Animated} 个动态指针。" +
                (lib.Skipped > 0 ? $" 跳过 {lib.Skipped} 个不可用文件。" : "") +
                (pointers.Fallback ? " 已恢复缺失指针的默认外观。" : ""));
        }
        catch (OperationCanceledException) { Notice("已取消扫描，保留原来的指针库"); }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice("扫描未完成，保留原来的指针库。" + ex.Message); }
        finally { libraryWork = null; LibraryBusy(false); }
    }

    void EditTheme(object sender, RoutedEventArgs e)
    {
        if (Browsing is not { Source: PackSource.Imported } pack || pointers.Definition(pack.Id) is not { } definition) return;
        EditPackDialog(pack, definition);
    }
    void ComposeTheme(object sender, RoutedEventArgs e)
    {
        var pack = Browsing;
        if (pack == null || pack.Source is PackSource.Builtin or PackSource.All)
            pack = new("custom", "我的方案", PackSource.Imported, [new(pointers.Selected(editing).Asset, CursorRole.Arrow)]);
        EditPackDialog(pack, null);
    }
    void EditPackDialog(CursorTheme pack, SavedTheme? definition)
    {
        var editor = new ThemeEditor(this, pack, definition, a => Thumbnail(a, editing));
        if (editor.ShowDialog() != true) return;
        try
        {
            string saved = pointers.Edit(definition?.Id, editor.PackName, editor.Roles);
            OpenBrowser(saved);
            Notice(definition == null ? $"新方案已保存。点「整套应用到 {Letter}」即可使用。" :
                "已保存方案。选用这套方案的鼠标会跟随新的角色设置。");
        }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException) { Notice(ex.Message); }
    }
    void RemoveTheme(object sender, RoutedEventArgs e)
    {
        if (Browsing is not { Source: PackSource.Imported } pack) return;
        if (MessageBox.Show(this, $"从指针库移除「{pack.Name}」？使用它的鼠标将恢复默认。原始文件会保留。", "移除方案",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            pointers.Remove(pack.Id);
            thumbnails.Clear();
            OpenBrowser();
            Notice("已移除方案，保留原始文件。");
        }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice("无法移除方案，请检查指针库目录。"); }
    }
}
