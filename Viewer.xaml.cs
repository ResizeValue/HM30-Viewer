using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using static HM30.Localization;

namespace HM30;

public partial class Viewer : Window
{
    readonly Player player;
    internal bool CanRestart => session == null && !busy && !diagnosing && IsEnabled && !IsMouseCaptureWithin;
    readonly DispatcherTimer toast = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
    readonly DispatcherTimer diagnostics = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
    bool measuring, groundUp, airUp;
    readonly Stopwatch fps = new Stopwatch();
    CancellationTokenSource session;
    WriteableBitmap frame;
    Uri active;
    int frames, generation;
    bool busy, full;
    WindowState previous;
    string detail = "", transport = "";
    static string Pictures => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "HM30");
    static Visibility ShowIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public Viewer(string decoder)
    {
        player = new Player(decoder);
        InitializeComponent();
        Profile.SelectionChanged += (_, _) => {
            if (active != null && !busy) ReadCamera(Profile, null);
        };
        InitializeLanguages();
        InitializeLinks();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SourceBox.SelectionChanged += (_, _) => UpdateRoute();
        Custom.TextChanged += (_, _) => UpdateRoute();
        Light.ValueChanged += (_, _) => Levels();
        Contrast.ValueChanged += (_, _) => Levels();
        Rotate.Click += (_, _) => Levels();
        Mirror.Click += (_, _) => Levels();
        toast.Tick += (_, _) => { Toast.Visibility = Visibility.Collapsed; toast.Stop(); };
        PreviewKeyDown += (_, e) => {
            if ((full && e.Key == Key.Escape) || e.Key == Key.F11) Fullscreen(null, null);
        };
        Loaded += (_, _) => { CheckUnits(); diagnostics.Start(); };
        diagnostics.Tick += (_, _) => { CheckUnits(); PollRecorder(); };
        Closing += (_, _) => { closing = true; session?.Cancel(); generation++; toast.Stop(); diagnostics.Stop(); };
        UpdateRoute();
        Levels();
    }

    long?[] lastPings;
    string checkingHost;

    string CameraHintKey()
    {
        if (Units.Visibility != Visibility.Visible) return "CheckCamera";
        if (airUp) return "CheckAir";
        if (groundUp) return "CheckGround";
        return "CheckNetwork";
    }

    string RouteForDisplay(string host)
    {
        if (active == null && groundUp && host.StartsWith("192.168.144."))
            return Network.Route("192.168.144.12");
        return Network.Route(host);
    }

    void DisplayPings(long?[] replies)
    {
        for (int i = 0; i < 2; i++)
        {
            var item = i == 0 ? Ground : Air;
            item.Text = replies[i] is long ms ? (ms == 0 ? "<1 " + T("Ms") : ms + " " + T("Ms")) : T("NoReply");
            item.Foreground = replies[i].HasValue ? (Brush)Resources["Mint"] : Brushes.SandyBrown;
        }
    }

    async void CheckUnits()
    {
        if (measuring || Units.Visibility != Visibility.Visible) return;
        measuring = true;
        try
        {
            var replies = await Task.WhenAll(Network.PingUnit(12), Network.PingUnit(11));
            groundUp = replies[0].HasValue; airUp = replies[1].HasValue;
            lastPings = replies;
            DisplayPings(replies);
            if (session == null && Units.Visibility == Visibility.Visible && !linkError)
            {
                Adapter.Text = RouteForDisplay(Network.A);
                if (groundUp || airUp)
                {
                    Message(Status, groundUp && airUp ? "BothOnline" : groundUp ? "GroundOnline" : "AirOnline");
                    Indicator.Fill = (Brush)Resources["Mint"];
                    if (Connect.IsEnabled) Message(Hint, "TryConnect");
                }
                else
                {
                    Message(Status, "Offline");
                    Indicator.Fill = Brushes.SlateGray;
                    UpdateRoute();
                }
            }
        }
        finally { measuring = false; }
    }

    void UpdateRoute()
    {
        Custom.Visibility = ShowIf(SourceBox.SelectedIndex == 3);
        try
        {
            var uri = Network.Streams(SourceBox.SelectedIndex, Custom.Text.Trim())[0];
            Units.Visibility = ShowIf(uri.Host.StartsWith("192.168.144."));
            Adapter.Text = RouteForDisplay(uri.Host);
            if (Units.Visibility != Visibility.Visible && session == null)
            {
                Message(Status, "Disconnected");
                Indicator.Fill = Brushes.SlateGray;
            }
            Message(Hint, ModeBox.SelectedIndex != (int)LinkMode.Router &&
                uri.Host.StartsWith("192.168.144.") && !Adapter.Text.Contains("192.168.144.")
                ? "WrongNetwork" : "CheckPower");
        }
        catch (FormatException) { Units.Visibility = Visibility.Collapsed; Message(Hint, "BadUrl"); Adapter.Text = "—"; }
    }

    void Tab(object sender, RoutedEventArgs e)
    {
        ConnectPanel.Visibility = ShowIf(sender == ConnectTab);
        ViewPanel.Visibility = ShowIf(sender == ImageTab);
        DevicePanel.Visibility = ShowIf(sender == CameraTab);
    }

    void Levels()
    {
        LightTitle.Text = T("Brightness") + "   " + Light.Value;
        ContrastTitle.Text = T("Contrast") + "   " + Contrast.Value;
        player.Lookup = Player.Levels((int)Light.Value, (int)Contrast.Value);
        Orientation.ScaleX = (Rotate.IsChecked == true ? -1 : 1) * (Mirror.IsChecked == true ? -1 : 1);
        Orientation.ScaleY = Rotate.IsChecked == true ? 1 : -1;
    }

    void Reset(object sender, RoutedEventArgs e)
    {
        Light.Value = Contrast.Value = 0;
        Mirror.IsChecked = Rotate.IsChecked = false;
        Levels();
    }

    void Idle(string title, string message, bool searching)
    {
        active = null; generation++;
        ResetCamera();
        Save.IsEnabled = false;
        Settings.Visibility = Visibility.Collapsed;
        Message(DeviceInfo, "AfterConnect");
        frame = null; Video.Source = null; Details.Text = "";
        Waiting.Visibility = Visibility.Visible;
        checkingHost = null;
        Message(Welcome, title);
        if (message == null) Instruction.Text = detail;
        else Message(Instruction, message);
        Message(Status, searching ? "Searching" : "Disconnected");
        Indicator.Fill = searching ? Brushes.Goldenrod : Brushes.SlateGray;
    }

    async void Toggle(object sender, RoutedEventArgs e)
    {
        if (session != null)
        {
            Connect.IsEnabled = false;
            session.Cancel();
            return;
        }
        Uri[] uris;
        try { uris = Network.Streams(SourceBox.SelectedIndex, Custom.Text.Trim()); }
        catch (FormatException) { Message(Hint, "BadUrl"); return; }
        var protocols = Transport.SelectedIndex == 0 ? new[] { "tcp","udp" } :
            new[] { Transport.SelectedIndex == 1 ? "tcp" : "udp" };
        session = new CancellationTokenSource();
        var stop = session.Token;
        linkError = false;
        restoreRequested = false;
        Inputs.ToolTip = T("LinkStopFirst");
        Connect.Content = T("Stop"); Inputs.IsEnabled = false; Inputs.Opacity = .65;
        outcomeKey = null;
        Outcome.Text = detail = "";
        Idle("SearchTitle", "CheckingLink", true);
        try
        {
            var reason = await Run(uris, protocols, stop);
            Idle("NoVideo", reason, false);
        }
        catch (OperationCanceledException)
        {
            Idle("Stopped", "Restart", false);
            UpdateRoute();
        }
        catch (LinkProblem ex)
        {
            ShowLinkFailure(ex.Message);
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            Idle("OpenError", null, false);
            Hint.Text = detail;
        }
        finally
        {
            bool restored = await ReleaseLink();
            if (!restored) ShowLinkFailure(T("LinkRestoreFailed"));
            else if (restoreRequested) Notify(T("LinkRestored"));
            Inputs.ToolTip = null;
            session.Dispose(); session = null;
            Inputs.Opacity = 1; Inputs.IsEnabled = Connect.IsEnabled = true;
            Connect.Content = T("Connect");
        }
    }

    async Task<string> Run(Uri[] uris, string[] protocols, CancellationToken stop)
    {
        Uri last = null;
        string preferred = null;
        bool tryAlternative = false;
        do
        {
            stop.ThrowIfCancellationRequested();
            if (!await PrepareLink(uris, tryAlternative, stop))
            {
                string missing = LinkPlan.Missing(selection.Mode);
                Message(Hint, missing);
                Message(Instruction, "LinkWaiting");
                if (Retry.IsChecked != true) return missing;
                await Task.Delay(2500, stop);
                continue;
            }
            stop.ThrowIfCancellationRequested();
            var offline = new HashSet<string>();
            bool found = false, lost = false;
            foreach (var uri in uris.OrderByDescending(u => u == last))
            {
                stop.ThrowIfCancellationRequested();
                if (offline.Contains(uri.Host)) continue;
                Adapter.Text = RouteForDisplay(uri.Host);
                checkingHost = uri.Host;
                Hint.Text = Instruction.Text = T("Checking", uri.Host);
                if (!await Network.Available(uri, stop)) { offline.Add(uri.Host); continue; }
                if (chosen != null && !chosen.Matches(uri.Host))
                {
                    offline.Add(uri.Host);
                    continue;
                }
                found = true;
                checkingHost = null;
                foreach (var mode in protocols.OrderByDescending(p => p == preferred))
                {
                    stop.ThrowIfCancellationRequested();
                    transport = mode.ToUpperInvariant();
                    Hint.Text = Instruction.Text = uri.AbsoluteUri + "  ·  " + transport;
                    lost = await Task.Run(() => player.Play(uri, mode, stop, (w,h,pixels) =>
                        Dispatcher.Invoke(() => {
                            if (!stop.IsCancellationRequested) Draw(uri, w, h, pixels);
                        }, DispatcherPriority.Background, stop), error => detail = error), stop);
                    stop.ThrowIfCancellationRequested();
                    if (!lost) continue;
                    last = uri; preferred = mode;
                    Idle("Lost", "NoFrames", true);
                    break;
                }
                if (lost) break;
            }
            stop.ThrowIfCancellationRequested();
            checkingHost = null;
            var reason = lost ? "Interrupted" : found ? "NoStream" : CameraHintKey();
            if (!found && selection.Mode == LinkMode.Auto && !tryAlternative && lease == null &&
                IpRoutes.Hosts.Contains(uris[0].Host))
            {
                tryAlternative = true;
                continue;
            }
            tryAlternative = !found && lease != null;
            Message(Hint, reason);
            if (Retry.IsChecked != true) return reason;
            Message(Welcome, lost ? "Lost" : "NoVideo");
            if (!found && airUp && groundUp && Units.Visibility == Visibility.Visible)
                Message(Welcome, "NoCamera");
            Message(Instruction, "Retry." + reason);
            await Task.Delay(3000, stop);
        } while (true);
    }

    void Draw(Uri uri, int w, int h, byte[] pixels)
    {
        if (active == null)
        {
            active = uri; generation++;
            Adapter.Text = Network.Route(uri.Host);
            Waiting.Visibility = Visibility.Collapsed;
            Save.IsEnabled = true; Status.Text = T("Live") + "  ·  " + transport;
            Indicator.Fill = (Brush)Resources["Mint"];
            fps.Restart(); frames = 0;
            if (!busy) ReadCamera(null, null);
        }
        if (frame == null || frame.PixelWidth != w || frame.PixelHeight != h)
        {
            frame = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
            Video.Source = frame;
        }
        frame.WritePixels(new Int32Rect(0,0,w,h), pixels, w * 4, 0);
        frames++;
        if (fps.ElapsedMilliseconds >= 1000)
        {
            Details.Text = $"{w} × {h}   ·   {frames * 1000.0 / fps.ElapsedMilliseconds:0} {T("Fps")}";
            frames = 0; fps.Restart();
        }
    }

    void Notify(string text)
    {
        Toast.Visibility = Visibility.Visible; ToastText.Text = text;
        toast.Stop(); toast.Start();
    }

    internal void SaveFrame(string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(frame, Orientation.Clone())));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    void Snapshot(object sender, RoutedEventArgs e)
    {
        if (frame == null) return;
        try
        {
            Directory.CreateDirectory(Pictures);
            string name = DateTime.Now.ToString("'HM30-'yyyyMMdd-HHmmss-fff'.png'");
            SaveFrame(Path.Combine(Pictures, name));
            Notify(T("Saved") + "  ·  " + name);
        }
        catch (Exception ex) { Notify(ex.Message); }
    }

    void Folder(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(Pictures); Process.Start(new ProcessStartInfo(Pictures) {UseShellExecute = true}); }
        catch (Exception ex) { Notify(ex.Message); }
    }

    void CopyInfo(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, "HM30 Viewer " + VersionLabel, ModeBox.Text, Adapter.Text, RouteInfo.Text, Status.Text,
                Units.Visibility == Visibility.Visible ? $"HM30 .12: {Ground.Text}, .11: {Air.Text}" : "",
                Hint.Text, Details.Text, DeviceInfo.Text, Outcome.Text, detail));
            Notify(T("Copied"));
        }
        catch { Notify(T("ClipboardBusy")); }
    }

    void OnVideoClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Fullscreen(null,null);
    }

    void Fullscreen(object sender, RoutedEventArgs e)
    {
        full = !full;
        if (full) previous = WindowState;
        WindowState = WindowState.Normal;
        WindowStyle = full ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = full ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = full ? WindowState.Maximized : previous;
        Header.Visibility = Toolbar.Visibility = Sidebar.Visibility = ShowIf(!full);
        ExitFull.Visibility = ShowIf(full);
        Shell.Margin = full ? new Thickness(0) : new Thickness(20,0,20,18);
    }

    void Help(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        string.Join("\n\n", T("Guide1"), T("Guide2"), T("Guide3"), T("Guide4"), T("Guide5"),
            $"HM30 Viewer {VersionLabel}  ·  {T("Independent")}  ·  FFmpeg 8.1.4 (LGPL 2.1+)"),
        T("HelpTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
}
