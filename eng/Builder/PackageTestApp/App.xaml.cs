using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace PackageTestApp;

public partial class App : Application
{
    internal Architecture ExpectedArchitecture { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        if (e.Args.Length != 1 || e.Args[0] is not ("win-x64" or "win-x86"))
        {
            Console.Error.WriteLine("Specify the expected process RID: win-x64 or win-x86.");
            Shutdown(1);
            return;
        }

        ExpectedArchitecture = e.Args[0] == "win-x64" ? Architecture.X64 : Architecture.X86;
        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Console.Error.WriteLine(e.Exception);
        Environment.ExitCode = 1;
        e.Handled = true;
        Current.Shutdown(1);
    }
}
