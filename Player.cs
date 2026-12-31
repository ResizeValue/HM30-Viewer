using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HM30;

internal sealed class Player
{
    readonly string decoder;
    internal volatile byte[] Lookup;
    internal Player(string decoder) { this.decoder = decoder; }

    internal static byte[] Levels(int light, int contrast)
    {
        if (light == 0 && contrast == 0) return null;
        var map = new byte[256];
        for (int i = 0; i < 256; i++)
            map[i] = (byte)Math.Max(0, Math.Min(255, (i - 128) * (1 + contrast / 100.0) + 128 + light));
        return map;
    }

    static unsafe void Correct(byte[] data, byte[] map)
    {
        if (map == null) return;
        fixed (byte* pixels = data, table = map)
            for (byte* p = pixels; p < pixels + data.Length; p += 4)
            {
                p[0] = table[p[0]]; p[1] = table[p[1]]; p[2] = table[p[2]];
            }
    }

    internal static void ReadAll(Stream input, byte[] data, int size)
    {
        int pos = 0;
        while (pos < size)
        {
            int read = input.Read(data, pos, size - pos);
            if (read == 0) throw new EndOfStreamException();
            pos += read;
        }
    }

    static void Terminate(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    internal bool Play(Uri uri, string transport, CancellationToken stop, Action<int,int,byte[]> show, Action<string> error)
    {
        var info = new ProcessStartInfo(decoder,
            $"-hide_banner -nostdin -loglevel error -rtsp_transport {transport} -timeout 4500000 " +
            "-analyzeduration 350000 -probesize 150000 -max_delay 100000 -threads 2 -flags low_delay " +
            $"-i \"{uri.AbsoluteUri}\" -map 0:v:0 -an -sn -dn -fps_mode passthrough -pix_fmt bgra -c:v bmp -f image2pipe pipe:1")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        stop.ThrowIfCancellationRequested();
        using var process = Process.Start(info);
        string last = null;
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) last = e.Data; };
        process.BeginErrorReadLine();
        using var abort = stop.Register(() => Terminate(process));
        var clock = Stopwatch.StartNew();
        long lastFrame = 0;
        using var watchdog = new Timer(_ => {
            long frame = Interlocked.Read(ref lastFrame);
            if (clock.ElapsedMilliseconds - frame > (frame == 0 ? 8000 : 4500)) Terminate(process);
        }, null, 1000, 500);
        bool received = false;
        try
        {
            using var pipe = process.StandardOutput.BaseStream;
            var head = new byte[54];
            byte[] pixels = null;
            while (!stop.IsCancellationRequested)
            {
                ReadAll(pipe, head, head.Length);
                int w = BitConverter.ToInt32(head, 18), h = BitConverter.ToInt32(head, 22);
                if (head[0] != 'B' || head[1] != 'M' || w <= 0 || w > 4096 || h <= 0 || h > 2160 ||
                    BitConverter.ToInt32(head, 10) != 54 || BitConverter.ToInt16(head, 28) != 32 ||
                    BitConverter.ToInt32(head, 2) != w * h * 4 + 54) throw new InvalidDataException();
                if (pixels == null || pixels.Length != w*h*4) pixels = new byte[w*h*4];
                ReadAll(pipe, pixels, pixels.Length);
                Correct(pixels, Lookup);
                Interlocked.Exchange(ref lastFrame, clock.ElapsedMilliseconds);
                show(w, h, pixels);
                received = true;
            }
        }
        catch (IOException) { }
        finally
        {
            Terminate(process);
            process.WaitForExit(1200);
        }
        if (!stop.IsCancellationRequested && last != null) error(last);
        return received;
    }
}