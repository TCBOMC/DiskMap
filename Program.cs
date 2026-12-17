using System;
using System.IO;
using DiskMap.Services;

namespace DiskMap;

public static class AppEntry
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0)
        {
            bool gui = args[0].Equals("gui", StringComparison.OrdinalIgnoreCase) ||
                       args[0].Equals("--gui", StringComparison.OrdinalIgnoreCase);
            if (!gui)
            {
                int code = Cli.Run(args);
                Environment.Exit(code);
                return;
            }
            if (args.Length > 1) App.StartupPath = args[1];
        }
        RunGui();
    }

    private static void RunGui()
    {
        NativeMethods.SetCurrentProcessExplicitAppUserModelID("TCBOMC.DiskMap.V1");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(_ =>
        {
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(queue);
            System.Threading.SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}

internal static class NativeMethods
{
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID_Native(string appId);

    public static void SetCurrentProcessExplicitAppUserModelID(string appId)
    {
        try { SetCurrentProcessExplicitAppUserModelID_Native(appId); } catch { }
    }
}
