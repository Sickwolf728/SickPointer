using System.Windows;

namespace SickPointer;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var preference = new LanguagePreference(CursorStore.UserDirectory);
        TextCatalog.Use(args is ["--pad", ..] ? Environment.GetEnvironmentVariable("SP_PAD_LANGUAGE") : preference.Read());
        Forms.Application.EnableVisualStyles();
        Forms.Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["--pad", _, _, _, _, _, _] && args.Skip(1).All(s => int.TryParse(s, out _)))
        {
            var n = args.Skip(1).Select(int.Parse).ToArray();
            if (n[0] == -1 || n[3] is < 200 or > 8192 || n[4] is < 200 or > 8192 || n[5] < 1) return 2;
            Forms.Application.Run(new PracticePad(n[0], new Rect(n[1], n[2], n[3], n[4]), n[5]));
            return 0;
        }
        if (args.Length != 0) return 2;
        using var single = new Mutex(true, @"Local\SickPointer.Panel.v1", out var owns);
        if (!owns)
        {
            MessageBox.Show(T("AlreadyRunning"), "SICK Pointer", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var panel = new PanelWindow(Bindings.Load(), RawDevices.List, true, languagePreference: preference);
            app.DispatcherUnhandledException += (_, e) =>
            {
                (app.MainWindow as PanelWindow)?.Halt(T("AppError"));
                MessageBox.Show(e.Exception.Message, "SICK Pointer", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            return app.Run(panel);
        }
        finally { RawDevices.Clear(); single.ReleaseMutex(); }
    }
}
