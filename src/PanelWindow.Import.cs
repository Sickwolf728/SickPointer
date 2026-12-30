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
            Title = T("ChooseFiles"),
            Filter = T("CursorFilter"),
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) await AddPaths(dialog.FileNames);
    }
    async void AddFolders(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("ChooseFolders"), Multiselect = true };
        if (dialog.ShowDialog(this) == true) await AddPaths(dialog.FolderNames);
    }

    void LibraryBusy(bool value)
    {
        SidePointers.IsEnabled = HelpButton.IsEnabled = ChooseA.IsEnabled = ChooseB.IsEnabled = ActiveExtra.IsEnabled = Navigation.IsEnabled = Browser.IsEnabled = SeatControls.IsEnabled = NewPack.IsEnabled =
            ImportFiles.IsEnabled = ImportFolders.IsEnabled = !value;
        IndexCursors.Content = value ? T("Cancel") : T("Scan");
    }
    internal async Task AddPaths(string[] paths)
    {
        if (libraryWork != null || session != null || busy) return;
        using var work = libraryWork = new CancellationTokenSource();
        LibraryBusy(true);
        Notice(T("CheckingFiles"));
        try
        {
            var import = await Task.Run(() => pointers.Prepare(paths, work.Token), work.Token);
            if (closing) return;
            work.Token.ThrowIfCancellationRequested();
            pointers.Import(import);
            thumbnails.Clear();
            OpenBrowser(import.Packs[0].Id);
            Notice(T("ImportSummary", import.Packs.Count, import.Packs.Sum(t => t.Files.Count)) +
                (import.Skipped > 0 ? T("SkippedImports", import.Skipped) : "") + T("ApplyHint"));
        }
        catch (OperationCanceledException) { Notice(T("ImportCanceled")); }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice(ex is InvalidDataException or InvalidOperationException ? ex.Message : T("ImportFailed")); }
        finally { libraryWork = null; LibraryBusy(false); }
    }

    async void ScanComputer(object sender, RoutedEventArgs e)
    {
        if (libraryWork != null) { libraryWork.Cancel(); return; }
        if (session != null || busy) return;
        string? pack = Browsing?.Id;
        using var work = libraryWork = new CancellationTokenSource();
        LibraryBusy(true);
        Notice(T("Scanning"));
        var progress = new Progress<int>(n =>
        {
            if (work == libraryWork) Notice(T("ScanProgress", n));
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
            Notice(T("ScanSummary", lib.Unique.Count, lib.Animated) +
                (lib.Skipped > 0 ? T("SkippedFiles", lib.Skipped) : "") +
                (pointers.Fallback ? T("RecoveredCursors") : ""));
        }
        catch (OperationCanceledException) { Notice(T("ScanCanceled")); }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice(T("ScanFailed") + ex.Message); }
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
            pack = new("custom", T("MyScheme"), PackSource.Imported, [new(pointers.Selected(editing).Asset, CursorRole.Arrow)]);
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
            Notice(definition == null ? T("SchemeCreated", Letter) :
                T("SchemeSaved"));
        }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException) { Notice(ex.Message); }
    }
    void RemoveTheme(object sender, RoutedEventArgs e)
    {
        if (Browsing is not { Source: PackSource.Imported } pack) return;
        if (MessageBox.Show(this, T("ConfirmRemove", pack.Name), T("RemoveScheme"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            pointers.Remove(pack.Id);
            thumbnails.Clear();
            OpenBrowser();
            Notice(T("SchemeRemoved"));
        }
        catch (Exception ex) when (CursorStore.Expected(ex) || ex is InvalidOperationException)
        { Notice(T("RemoveFailed")); }
    }
}
