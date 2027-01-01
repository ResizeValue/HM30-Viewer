using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;

namespace HM30;

internal static class Startup
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle, int mode);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);

    internal static string Data => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HM30 Viewer");

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length != 0 && args[0] == "--hm30-link")
        {
            Environment.ExitCode = LinkLease.Serve(args);
            return;
        }
        using var guard = new Mutex(false, @"Local\HM30Viewer.Windows");
        bool first;
        try { first = guard.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            var me = Process.GetCurrentProcess();
            foreach (var other in Process.GetProcessesByName(me.ProcessName))
            {
                if (other.Id == me.Id || other.SessionId != me.SessionId || other.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(other.MainWindowHandle)) ShowWindowAsync(other.MainWindowHandle, 9);
                SetForegroundWindow(other.MainWindowHandle);
                break;
            }
            return;
        }
        string confirmation = args.Length == 2 && args[0] == "--updated" &&
            Guid.TryParseExact(args[1], "N", out _) ? args[1] : null;
        try
        {
            var update = new Updater();
            if (confirmation == null && update.Installed() && update.Launch(guard)) return;
            var app = new Application();
            var window = new Viewer(ExtractDecoder());
            if (confirmation != null)
                window.ContentRendered += Ready;
            window.ContentRendered += Check;
            app.Run(window);

            async void Ready(object sender, EventArgs e)
            {
                window.ContentRendered -= Ready;
                await System.Threading.Tasks.Task.Delay(1000);
                if (window.IsVisible) Updater.SignalReady(confirmation);
            }
            async void Check(object sender, EventArgs e)
            {
                window.ContentRendered -= Check;
                if (await update.Prepare() && window.IsVisible && window.CanRestart)
                {
                    window.Hide();
                    if (update.Launch(guard)) window.Close();
                    else window.Show();
                }
            }
        }
        catch (Exception e)
        {
            if (confirmation == null)
                MessageBox.Show(e.GetBaseException().Message, "HM30 Viewer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal static string ExtractDecoder()
    {
        Directory.CreateDirectory(Data);
        using var source = typeof(Startup).Assembly.GetManifestResourceStream("ffmpeg.exe");
        using var hash = SHA256.Create();
        var expected = hash.ComputeHash(source);
        string path = Path.Combine(Data, "ffmpeg-" + BitConverter.ToString(expected, 0, 8).Replace("-", "") + ".exe");
        if (File.Exists(path))
        {
            using var original = File.OpenRead(path);
            if (hash.ComputeHash(original).SequenceEqual(expected)) return path;
        }
        source.Position = 0;
        using var file = File.Create(path);
        source.CopyTo(file);
        return path;
    }
}
