using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HM30;

internal sealed class Updater
{
    const string Releases = "https://github.com/ResizeValue/HM30-Viewer/releases/";
    const int MaxSize = 64 * 1024 * 1024;
    static readonly string Root = Path.Combine(Startup.Data, "versions");
    static readonly string Failure = Path.Combine(Root, "failed.txt");
    static readonly string Current = Localization.VersionLabel;
    string version, digest;
    int size;
    string Folder => Path.Combine(Root, version);
    string Executable => Path.Combine(Folder, "HM30 Viewer.exe");
    string Manifest => Path.Combine(Folder, "release.txt");

    internal static void SignalReady(string id)
    {
        try
        {
            using var ready = EventWaitHandle.OpenExisting(@"Local\HM30-Ready-" + id);
            ready.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { }
    }

    static void Log(string message)
    {
        try { File.WriteAllText(Path.Combine(Startup.Data, "update.log"), $"{DateTime.UtcNow:u} {message}"); }
        catch (Exception) { }
    }

    bool VerifyManifest(string text)
    {
        if (text.Length > 4096) return false;
        var lines = text.TrimEnd('\r','\n').Replace("\r\n","\n").Split('\n');
        if (lines.Length != 5 || lines[0] != "HM30-Viewer/windows-x64" ||
            !Regex.IsMatch(lines[1], @"^[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}$") ||
            !Version.TryParse(lines[1], out var next) || next.ToString(3) != lines[1] ||
            next <= Version.Parse(Current) || !int.TryParse(lines[2], out var length) ||
            length < 1024 || length > MaxSize || !Regex.IsMatch(lines[3], "^[A-F0-9]{64}$"))
            return false;
        using var reader = new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("release-key"));
        using var rsa = RSA.Create();
        rsa.FromXmlString(reader.ReadToEnd());
        var body = Encoding.ASCII.GetBytes(string.Join("\n", lines, 0, 4));
        if (!rsa.VerifyData(body, Convert.FromBase64String(lines[4]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            return false;
        if (File.Exists(Failure) && File.ReadAllText(Failure) == lines[3]) return false;
        version = lines[1];
        size = length;
        digest = lines[3];
        return true;
    }

    bool ValidFile()
    {
        if (!File.Exists(Executable) || new FileInfo(Executable).Length != size) return false;
        using var file = File.OpenRead(Executable);
        using var sha = SHA256.Create();
        if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-","") != digest) return false;
        var assembly = AssemblyName.GetAssemblyName(Executable);
        return assembly.Version.ToString(3) == version && assembly.Name == typeof(Startup).Assembly.GetName().Name;
    }

    static async Task<byte[]> Fetch(HttpClient client, string url, int limit, int seconds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = timeout.Token;
        var uri = new Uri(url);
        for (int redirects = 0; redirects < 5; redirects++)
        {
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                (uri.Host != "github.com" && uri.Host != "release-assets.githubusercontent.com" &&
                 uri.Host != "objects.githubusercontent.com")) throw new InvalidDataException();
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location != null)
            {
                uri = new Uri(uri, response.Headers.Location);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException();
            using var content = await response.Content.ReadAsStreamAsync();
            using var cancel = token.Register(() => content.Dispose());
            using var output = new MemoryStream();
            var buf = new byte[65536];
            while (true)
            {
                int n = await content.ReadAsync(buf,0,buf.Length,token);
                if (n == 0) return output.ToArray();
                if (output.Length + n > limit) throw new InvalidDataException();
                output.Write(buf,0,n);
            }
        }
        throw new InvalidDataException();
    }

    internal bool Installed()
    {
        string[] directories;
        try { directories = Directory.GetDirectories(Root); }
        catch (Exception) { return false; }
        var best = Version.Parse(Current);
        string selected = null;
        foreach (var path in directories)
        {
            try
            {
                var file = Path.Combine(path, "release.txt");
                if (!Version.TryParse(Path.GetFileName(path), out var candidate) || candidate <= best ||
                    !File.Exists(file) || new FileInfo(file).Length > 4096) continue;
                var text = File.ReadAllText(file);
                if (VerifyManifest(text) && Folder == path && ValidFile())
                {
                    best = candidate;
                    selected = text;
                }
            }
            catch (Exception) { }
        }
        return selected != null && VerifyManifest(selected);
    }

    internal Task<bool> Prepare() => Task.Run(async () =>
    {
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            client.DefaultRequestHeaders.UserAgent.ParseAdd("HM30-Viewer/" + Current);
            var manifest = Encoding.ASCII.GetString(await Fetch(client, Releases + "latest/download/HM30-Viewer-update.txt", 4096, 8));
            if (!VerifyManifest(manifest)) return false;
            var payload = await Fetch(client, Releases + "download/v" + version + "/HM30-Viewer-win-x64.exe", size, 90);
            return Stage(manifest, payload);
        }
        catch (Exception e) { Log("Update skipped: " + e.GetType().Name); return false; }
    });

    internal bool Stage(string manifest, byte[] payload)
    {
        if (!VerifyManifest(manifest) || payload.Length != size) return false;
        using var hash = SHA256.Create();
        if (BitConverter.ToString(hash.ComputeHash(payload)).Replace("-","") != digest) return false;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Executable, payload);
        if (!ValidFile()) return false;
        File.WriteAllText(Manifest, manifest);
        Log("Installed " + version);
        return true;
    }

    internal bool Launch(Mutex guard)
    {
        bool released = false;
        try
        {
            string id = Guid.NewGuid().ToString("N");
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\HM30-Ready-" + id);
            using var locked = File.OpenRead(Executable);
            if (!ValidFile()) return false;
            guard.ReleaseMutex();
            released = true;
            using var replacement = Process.Start(new ProcessStartInfo(Executable, "--updated " + id) {
                WorkingDirectory = Folder, UseShellExecute = false
            });
            for (int i = 0; i < 150; i++)
            {
                if (ready.WaitOne(200)) return true;
                if (replacement.HasExited) break;
            }
            File.WriteAllText(Failure, digest);
            if (!replacement.HasExited) return true;
        }
        catch (Exception e) { Log("Startup failed: " + e.GetType().Name); }
        if (!released) return false;
        try { return !guard.WaitOne(0); }
        catch (AbandonedMutexException) { return false; }
    }
}
