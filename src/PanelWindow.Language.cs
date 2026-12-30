using System.Windows;
using System.Windows.Controls;

namespace SickPointer;

public partial class PanelWindow
{
    readonly CursorStore store;
    sealed record LanguageItem(string? Code, string Label)
    {
        public override string ToString() => Label;
    }

    void InitializeLanguages(LanguagePreference? preference)
    {
        var choices = new[] { new LanguageItem(null, T("SystemLanguage")) }
            .Concat(TextCatalog.Names.Select(p => new LanguageItem(p.Key, p.Value))).ToList();
        LanguagePicker.ItemsSource = choices;
        string? codeOnDisk = preference?.Read();
        var saved = choices.First(i => i.Code == codeOnDisk);
        LanguagePicker.SelectedItem = saved;
        LanguagePicker.ToolTip = T("LanguageHint") + "\n" + T("SystemName", TextCatalog.Names[TextCatalog.SystemCode]);
        if (preference == null) return;

        // Wait for the popup to close before replacing a window. Keyboard navigation while
        // the popup is open should not rebuild the panel on every arrow press.
        void Commit()
        {
            if (closing || LanguagePicker.IsDropDownOpen || LanguagePicker.SelectedItem is not LanguageItem item || item == saved) return;
            if (!preference.Save(item.Code))
            {
                LanguagePicker.SelectedItem = saved;
                Notice(T("LanguageError"));
                return;
            }
            saved = item;
            string code = item.Code ?? TextCatalog.SystemCode;
            if (code == TextCatalog.Active) { Notice(T("Ready")); return; }
            if (busy || session != null || links.Count != 0 || learning >= 0 || libraryWork != null)
            {
                Notice(T("LanguageSaved", item.Label));
                return;
            }
            ReopenInLanguage(code, preference);
        }
        LanguagePicker.DropDownClosed += (_, _) => Dispatcher.InvokeAsync(Commit);
        LanguagePicker.SelectionChanged += (_, _) =>
        {
            if (!LanguagePicker.IsDropDownOpen) Dispatcher.InvokeAsync(Commit);
        };
    }

    // Recreate the idle view, including XAML templates, accessibility names and the
    // catalog of system cursors. Do not restart the process or give up its single-instance lock.
    void ReopenInLanguage(string code, LanguagePreference preference)
    {
        var bounds = RestoreBounds;
        string previous = TextCatalog.Active;
        PanelWindow? next = null;
        try
        {
            TextCatalog.Use(code);
            next = new PanelWindow(config, enumerate, saveSettings, store, preference)
            {
                ShowActivated = ShowActivated, ShowInTaskbar = ShowInTaskbar,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
                WindowState = WindowState
            };
            next.Speed.Value = Speed.Value;
            next.editing = editing;
            next.Show();
            next.SetFolded(folded);
            if (DeviceTab.IsChecked == true) next.DeviceTab.IsChecked = true;
            if (ApiTab.IsChecked == true) next.ApiTab.IsChecked = true;
            if (LibraryTab.IsChecked == true)
            {
                next.LibraryTab.IsChecked = true;
                if (Browsing is { } pack)
                {
                    var item = next.ThemeList.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is CursorTheme t && t.Id == pack.Id);
                    if (item != null) { next.ThemeList.SelectedItem = item; next.ThemeList.ScrollIntoView(item); }
                }
                next.Filter.Text = Filter.Text;
            }
            static void RestoreChoice(ComboBox from, ComboBox to)
            {
                if (from.SelectedItem is not Choice { Target: { } old }) return;
                var match = to.Items.OfType<Choice>().FirstOrDefault(c => c.Target?.Handle == old.Handle && c.Target.Pid == old.Pid);
                if (match != null) to.SelectedItem = match;
            }
            if (targets.Values.Append(ApiWindow).Any(c => c.SelectedItem is Choice { Target: not null }))
            {
                next.LoadWindows();
                foreach (var (seat, box) in targets) RestoreChoice(box, next.targets[seat]);
                RestoreChoice(ApiWindow, next.ApiWindow);
            }
        }
        catch
        {
            TextCatalog.Use(previous);
            next?.Close();
            Notice(T("LanguageSaved", TextCatalog.Names[code]));
            return;
        }
        if (Application.Current?.MainWindow == this) Application.Current.MainWindow = next;
        Close();
    }
}
