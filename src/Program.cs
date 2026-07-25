using System.Windows;

namespace MysticLite;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, "MysticLite_SingleInstance", out var isNew);
        if (!isNew) return;

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) => e.Handled = true;
        app.Run(new MainWindow());
    }
}
