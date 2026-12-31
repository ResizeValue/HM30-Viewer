using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

using static HM30.Localization;

namespace HM30;

public partial class Viewer
{
    static readonly int[] Widths = {1280, 1920, 2560, 3840};
    static readonly int[] Heights = {720, 1080, 1440, 2160};
    StreamSettings shownSettings;
    string outcomeKey, outcomeHost, model = "SIYI";
    int recordState = -1, statusRevision;
    bool polling;
    byte SelectedStream => Profile.SelectedIndex switch { 1 => (byte)0, 2 => (byte)2, _ => (byte)1 };

    void ResetCamera()
    {
        statusRevision++;
        recordState = -1;
        CameraId.Text = model = "SIYI";
        Profile.SelectedIndex = 0;
        SDPanel.Visibility = SubProfile.Visibility = CaptureInfo.Visibility = RecordingBadge.Visibility = Visibility.Collapsed;
        Profile.IsEnabled = ReadButton.IsEnabled = false;
        shownSettings = null;
    }

    void DisplaySettings(StreamSettings value)
    {
        shownSettings = value;
        DeviceInfo.Text = value.Description;
        bool high = value.Stream == 0 && (model == "A8 mini" || value.Width > 1920);
        TwoK.Visibility = FourK.Visibility = HighMode.Visibility = ShowIf(high);
        int index = Array.IndexOf(Widths, value.Width);
        Resolution.SelectedIndex = index >= 0 && Heights[index] == value.Height && (index < 2 || high) ? index : -1;
        Codec.SelectedIndex = value.Codec - 1;
        Rate.Text = value.Kbps.ToString();
        Presets.Children.Clear();
        var rates = value.Stream == 0 ? new[] {4000,8000,12000,20000} : new[] {1000,2000,4000,6000};
        foreach (int rate in rates)
        {
            var button = new Button {
                Content = rate.ToString(), Margin = new Thickness(2,0,2,0),
                FontSize = 12, Padding = new Thickness(1,6,1,6)
            };
            button.Click += (_,_) => Rate.Text = rate.ToString();
            Presets.Children.Add(button);
        }
        Settings.Visibility = Visibility.Visible;
        UpdateLock();
    }

    void UpdateLock()
    {
        bool locked = SelectedStream == 0 && recordState == 1;
        Apply.IsEnabled = !locked;
        Locked.Visibility = ShowIf(locked);
    }

    void SetBusy(bool value)
    {
        busy = value;
        statusRevision++;
        Profile.IsEnabled = ReadButton.IsEnabled = !busy && active != null;
        Settings.IsEnabled = SDPanel.IsEnabled = !busy;
    }

    void FinishRequest(int version)
    {
        SetBusy(false);
        if (version != generation && active != null) ReadCamera(null, null);
    }

    void DisplayRecorder(int state)
    {
        recordState = state;
        RecordingBadge.Visibility = ShowIf(state == 1);
        SDPanel.Visibility = Visibility.Visible;
        Message(CardStatus, state switch {
            0 => "RecordReady", 1 => "RecordActive", 2 => "NoCard", 3 => "CardError", _ => "UnknownResult"
        });
        CardStatus.Foreground = state switch {
            0 => (System.Windows.Media.Brush)Resources["Mint"],
            1 => System.Windows.Media.Brushes.Salmon,
            _ => System.Windows.Media.Brushes.SandyBrown
        };
        Record.IsEnabled = Capture.IsEnabled = state == 0 || state == 1;
        Message(RecordTitle, state == 1 ? "StopRecord" : "StartRecord");
        UpdateLock();
    }

    async void PollRecorder()
    {
        if (active == null || busy || polling || SDPanel.Visibility != Visibility.Visible) return;
        int revision = statusRevision;
        polling = true;
        try
        {
            int state = await Siyi.RecordState(active.Host);
            if (revision == statusRevision) DisplayRecorder(state);
        }
        catch (Exception) { if (revision == statusRevision) DisplayRecorder(-1); }
        finally { polling = false; }
    }

    async Task Identify(string host, int version)
    {
        try
        {
            string name = await Siyi.Model(host);
            if (version != generation) return;
            model = name;
            SubProfile.Visibility = ShowIf(name == "ZT6" || name == "ZT30");
        }
        catch (Exception) { }
    }

    async Task<string> ReadFirmware(string host)
    {
        try { return await Siyi.Firmware(host); }
        catch (Exception) { return ""; }
    }

    async Task ReadRecorder(string host, int version)
    {
        try
        {
            int state = await Siyi.RecordState(host);
            if (version == generation) DisplayRecorder(state);
        }
        catch (Exception)
        {
            if (version == generation && SDPanel.Visibility == Visibility.Visible) DisplayRecorder(-1);
        }
    }

    async void ReadCamera(object sender, RoutedEventArgs e)
    {
        if (active == null || busy) return;
        int version = generation;
        var host = active.Host;
        var stream = SelectedStream;
        SetBusy(true);
        Settings.Visibility = Visibility.Collapsed;
        Message(DeviceInfo, "CheckingSdk");
        if (sender != null) { outcomeKey = null; Outcome.Text = ""; }
        var recorder = ReadRecorder(host, version);
        bool identify = sender != Profile;
        var hardware = identify ? Identify(host, version) : Task.CompletedTask;
        var firmware = identify ? ReadFirmware(host) : Task.FromResult("");
        try
        {
            StreamSettings result = null;
            try { result = await Siyi.Read(host, stream); }
            catch (Exception) { }
            await Task.WhenAll(recorder, hardware, firmware);
            if (version != generation) return;
            if (identify) CameraId.Text = model + (firmware.Result == "" ? "" : "   ·   v" + firmware.Result);
            if (result == null) Message(DeviceInfo, stream == 1 ? "NoSdk" : "NoProfile");
            else DisplaySettings(result);
        }
        finally { FinishRequest(version); }
    }

    async void ToggleRecord(object sender, RoutedEventArgs e)
    {
        if (active == null || busy || (recordState != 0 && recordState != 1)) return;
        int version = generation, before = recordState;
        string host = active.Host;
        SetBusy(true);
        CaptureInfo.Visibility = Visibility.Collapsed;
        try
        {
            int current = await Siyi.RecordState(host);
            if (version != generation) return;
            if (before != current) { DisplayRecorder(current); return; }
            await Siyi.ToggleRecording(host);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(420);
                if (version != generation) return;
                current = await Siyi.RecordState(host);
                if (version != generation) return;
                if (current != before) { DisplayRecorder(current); return; }
            }
            DisplayRecorder(-1);
        }
        catch (Exception) { if (version == generation) DisplayRecorder(-1); }
        finally { FinishRequest(version); }
    }

    async void TakePhoto(object sender, RoutedEventArgs e)
    {
        if (active == null || busy || (recordState != 0 && recordState != 1)) return;
        int version = generation;
        SetBusy(true);
        CaptureInfo.Visibility = Visibility.Visible;
        Message(CaptureInfo, "Waiting");
        try
        {
            bool success = await Siyi.Photo(active.Host);
            if (version == generation) Message(CaptureInfo, success ? "PhotoDone" : "PhotoFailed");
        }
        catch (Exception) { if (version == generation) Message(CaptureInfo, "UnknownResult"); }
        finally { FinishRequest(version); }
    }

    async void ApplyCamera(object sender, RoutedEventArgs e)
    {
        if (active == null || busy || Settings.Visibility != Visibility.Visible ||
            shownSettings == null || shownSettings.Stream != SelectedStream) return;
        outcomeKey = null;
        int index = Resolution.SelectedIndex;
        if (index < 0 || !int.TryParse(Rate.Text, out var kbps) || kbps < 100 || kbps > 65535)
        {
            Message(Outcome, "RateError");
            return;
        }
        var value = new StreamSettings {
            Stream = SelectedStream, Width = Widths[index], Height = Heights[index],
            Codec = (byte)(Codec.SelectedIndex + 1), Kbps = kbps
        };
        int version = generation;
        string host = active.Host;
        string prompt = value.Stream switch {0 => "RecordConfirm", 2 => "SubConfirm", _ => "Confirm"};
        if (MessageBox.Show(this, T(prompt, host, value.Label), T("Writing"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || version != generation) return;
        outcomeHost = host;
        SetBusy(true);
        Message(Outcome, "Waiting");
        try
        {
            if (value.Stream == 0 && SDPanel.Visibility == Visibility.Visible)
            {
                int current = await Siyi.RecordState(host);
                if (version != generation) return;
                DisplayRecorder(current);
                if (current == 1) { Message(Outcome, "RecordingLocked"); return; }
            }
            var accepted = await Siyi.Write(host, value);
            if (version != generation) return;
            if (!accepted) { Message(Outcome, "Rejected"); return; }
            await Task.Delay(800);
            if (version != generation) return;
            var actual = await Siyi.Read(host, value.Stream);
            if (version != generation) return;
            DisplaySettings(actual);
            outcomeKey = value.Same(actual) ? "Confirmed" : "Mismatch";
            Outcome.Text = T(outcomeKey, host);
        }
        catch (Exception)
        {
            outcomeKey = "Unconfirmed";
            Outcome.Text = T(outcomeKey, host);
        }
        finally
        {
            if (version != generation && active == null)
            {
                outcomeKey = "Unconfirmed";
                Outcome.Text = T(outcomeKey, host);
            }
            FinishRequest(version);
        }
    }

    internal static string ReplaceIp(string text, string address)
    {
        var pattern = new Regex(@"(?im)^([ \t]*IP[ \t]*=[ \t]*)(?:[0-9.]*)([ \t]*\r?)$");
        if (pattern.Matches(text).Count != 1 || (address != Network.A && address != Network.B))
            throw new InvalidDataException(T("InvalidFile"));
        return pattern.Replace(text, m => m.Groups[1].Value + address + m.Groups[2].Value);
    }

    string SelectAddress(string current)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        var window = new Window {
            Owner = this, Title = "R1 / R1M", Width = 402, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = Sidebar.Background, Foreground = Foreground, Content = panel, Resources = Resources
        };
        panel.Children.Add(new TextBlock { Text = T("Current"), FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = current, FontSize = 22, Margin = new Thickness(0,4,0,14) });
        panel.Children.Add(new TextBlock { Text = T("Choose"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,0,8) });
        string result = null;
        foreach (var address in new[] { Network.A, Network.B })
        {
            var button = new Button { Content = T("WriteIp", address), Margin = new Thickness(0,8,0,0) };
            button.Click += (_,_) => { result = address; window.Close(); };
            panel.Children.Add(button);
        }
        var cancel = new Button { Content = T("Cancel"), IsCancel = true, Margin = new Thickness(0,16,0,0) };
        panel.Children.Add(cancel);
        window.ShowDialog();
        return result;
    }

    void Card(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = T("SelectFile"), Filter = "SIYI|setip.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string path = dialog.FileName;
            string cur = Path.Combine(Path.GetDirectoryName(path),"curip.txt");
            if (!Path.GetFileName(path).Equals("setip.txt", StringComparison.OrdinalIgnoreCase) ||
                new FileInfo(path).Length > 16384 || !File.Exists(cur) || new FileInfo(cur).Length > 16384)
                throw new InvalidDataException(T("Original"));
            var encoding = Encoding.GetEncoding(28591);
            string text = encoding.GetString(File.ReadAllBytes(path));
            var match = Regex.Match(File.ReadAllText(cur), @"(?im)^\s*IP\s*=\s*([0-9.]+)");
            if (!match.Success) throw new InvalidDataException(T("MissingIp"));
            string address = SelectAddress(match.Groups[1].Value);
            if (address == null) return;
            string updated = ReplaceIp(text, address);
            string backup = Path.Combine(Startup.Data, "setip-" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".bak");
            if (encoding.GetString(File.ReadAllBytes(path)) != text) throw new IOException(T("Changed"));
            File.Copy(path, backup);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = encoding.GetBytes(updated);
                file.Write(bytes, 0, bytes.Length);
                file.SetLength(bytes.Length);
                file.Flush(true);
            }
            MessageBox.Show(this, T("CardDone", address, backup), "R1 / R1M");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "R1 / R1M"); }
    }
}
