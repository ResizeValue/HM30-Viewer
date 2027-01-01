using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using static HM30.Localization;

namespace HM30;

internal static class Network
{
    internal const string A = "192.168.144.25", B = "192.168.144.26";

    internal static Task<long?> PingUnit(int suffix) => PingAddress("192.168.144." + suffix);

    internal static async Task<long?> PingAddress(string address)
    {
        try
        {
            using var ping = new Ping();
            var ip = IPAddress.Parse(address);
            var reply = await ping.SendPingAsync(ip, 850);
            if (reply.Status == IPStatus.Success && ip.Equals(reply.Address)) return reply.RoundtripTime;
        }
        catch (PingException) { }
        catch (SocketException) { }
        return null;
    }

    internal static Uri[] Streams(int choice, string custom)
    {
        if (choice == 3)
        {
            if (!Regex.IsMatch(custom, @"^rtsp://[0-9.]+(:[0-9]{1,5})?/[a-zA-Z0-9._~/?=&%+-]+$",
                    RegexOptions.IgnoreCase) || !Uri.TryCreate(custom, UriKind.Absolute, out var uri)
                    || uri.HostNameType != UriHostNameType.IPv4 || uri.Port == 0)
                throw new FormatException(T("BadUrl"));
            return new[] {uri};
        }
        string[] hosts = choice == 0 ? new[] { A, B } : new[] { choice == 1 ? A : B };
        return hosts.SelectMany(host => new[] { "main.264", "video1", "video2", "ch01.264" }
            .Select(path => new Uri($"rtsp://{host}:8554/{path}"))).ToArray();
    }

    internal static string Route(string host)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(IPAddress.Parse(host), 8554);
            var local = ((IPEndPoint)socket.LocalEndPoint).Address;
            var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.GetIPProperties().UnicastAddresses.Any(ip => ip.Address.Equals(local)));
            string kind = adapter?.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" :
                adapter?.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : adapter?.Name ?? "IPv4";
            return kind + "   ·   " + local;
        }
        catch { return T("NoRoute"); }
    }

    internal static async Task<bool> Available(Uri uri, CancellationToken stop)
    {
        using var socket = new TcpClient();
        try
        {
            var task = socket.ConnectAsync(IPAddress.Parse(uri.Host), uri.Port < 0 ? 554 : uri.Port);
            if (task != await Task.WhenAny(task, Task.Delay(1400, stop))) return false;
            await task;
            return true;
        }
        catch (SocketException) { return false; }
    }
}

internal sealed class StreamSettings
{
    internal byte Stream = 1;
    internal byte Codec;
    internal int Width, Height, Kbps, Fps;
    internal string Label => $"{Width} × {Height}  ·  H.{(Codec == 1 ? 264 : 265)}  ·  {Kbps} {T("Kbps")}";
    internal string Description => Label + (Fps > 0 ? $"  ·  {Fps} {T("Fps")}" : "");
    internal bool Same(StreamSettings value) => Stream == value.Stream && Width == value.Width && Height == value.Height &&
                                              Kbps == value.Kbps && Codec == value.Codec;
}

internal static class Siyi
{
    static int sequence;
    static ushort Crc(byte[] bytes, int length)
    {
        ushort crc = 0;
        for (int i = 0; i < length; i++)
        {
            crc ^= (ushort)(bytes[i] << 8);
            for (int j = 0; j < 8; j++)
                crc = (ushort)((crc << 1) ^ ((crc & 0x8000) == 0 ? 0 : 0x1021));
        }
        return crc;
    }

    internal static byte[] Packet(byte cmd, ushort seq, byte[] data)
    {
        var bytes = new byte[10 + data.Length];
        bytes[0] = 0x55; bytes[1] = 0x66; bytes[2] = 1;
        bytes[3] = (byte)data.Length;
        bytes[5] = (byte)seq; bytes[6] = (byte)(seq >> 8); bytes[7] = cmd;
        data.CopyTo(bytes, 8);
        BitConverter.GetBytes(Crc(bytes, bytes.Length - 2)).CopyTo(bytes, bytes.Length - 2);
        return bytes;
    }

    static async Task<byte[]> Request(string host, byte cmd, byte[] data, byte? response = null)
    {
        using var udp = new UdpClient();
        udp.Connect(IPAddress.Parse(host), 37260);
        var packet = Packet(cmd, (ushort)Interlocked.Increment(ref sequence), data);
        await udp.SendAsync(packet, packet.Length);
        var deadline = Task.Delay(1800);
        while (true)
        {
            var receive = udp.ReceiveAsync();
            if (await Task.WhenAny(receive, deadline) != receive) throw new TimeoutException();
            var b = (await receive).Buffer;
            if (b.Length >= 10 && b[0] == 0x55 && b[1] == 0x66 && b[7] == (response ?? cmd) &&
                BitConverter.ToUInt16(b, 3) == b.Length - 10 &&
                Crc(b, b.Length - 2) == BitConverter.ToUInt16(b, b.Length - 2))
                return b.Skip(8).Take(b.Length - 10).ToArray();
        }
    }

    internal static async Task<string> Model(string host)
    {
        var b = await Request(host, 2, Array.Empty<byte>());
        if (b.Length < 2) return "SIYI";
        return System.Text.Encoding.ASCII.GetString(b,0,2).ToUpperInvariant() switch {
            "73" => "A8 mini", "75" => "A2 mini", "6B" => "ZR10", "78" => "ZR30",
            "82" => "ZT6", "7A" => "ZT30", _ => "SIYI"
        };
    }

    internal static async Task<string> Firmware(string host)
    {
        var b = await Request(host, 1, Array.Empty<byte>());
        return b.Length >= 4 && (b[0] | b[1] | b[2]) != 0 ? $"{b[2]}.{b[1]}.{b[0]}" : "";
    }

    internal static async Task<int> RecordState(string host)
    {
        var b = await Request(host, 0x0A, Array.Empty<byte>());
        if (b.Length < 4 || b[3] > 3) throw new InvalidDataException();
        return b[3];
    }

    internal static async Task ToggleRecording(string host)
    {
        using var udp = new UdpClient();
        udp.Connect(IPAddress.Parse(host), 37260);
        // This command toggles state and has no ACK. Never retry on a missing response.
        var packet = Packet(0x0C, (ushort)Interlocked.Increment(ref sequence), new byte[] {2});
        await udp.SendAsync(packet, packet.Length);
    }

    internal static async Task<bool> Photo(string host)
    {
        var b = await Request(host, 0x0C, new byte[] {0}, 0x0B);
        if (b.Length != 1 || b[0] > 1) throw new InvalidDataException();
        return b[0] == 0;
    }

    internal static async Task<StreamSettings> Read(string host, byte stream)
    {
        if (stream > 2) throw new ArgumentOutOfRangeException(nameof(stream));
        var b = await Request(host, 0x20, new byte[] {stream});
        if (b.Length != 9 || b[0] != stream || (b[1] != 1 && b[1] != 2)) throw new InvalidDataException();
        var value = new StreamSettings {
            Stream = stream, Codec = b[1], Width = BitConverter.ToUInt16(b, 2), Height = BitConverter.ToUInt16(b, 4),
            Kbps = BitConverter.ToUInt16(b, 6), Fps = b[8]
        };
        if (value.Width == 0 || value.Height == 0 || value.Kbps == 0) throw new InvalidDataException();
        return value;
    }

    internal static async Task<bool> Write(string host, StreamSettings value)
    {
        bool high = value.Stream == 0 && ((value.Width == 2560 && value.Height == 1440) ||
                                        (value.Width == 3840 && value.Height == 2160));
        if (value.Stream > 2 || !(high || (value.Width == 1280 && value.Height == 720) || (value.Width == 1920 && value.Height == 1080)) ||
            value.Kbps < 100 || value.Kbps > 65535 || (value.Codec != 1 && value.Codec != 2))
            throw new ArgumentOutOfRangeException();
        var payload = new byte[] {value.Stream, value.Codec, (byte)value.Width, (byte)(value.Width >> 8),
            (byte)value.Height, (byte)(value.Height >> 8), (byte)value.Kbps, (byte)(value.Kbps >> 8), 0};
        var ack = await Request(host, 0x21, payload);
        return ack.Length == 2 && ack[0] == value.Stream && ack[1] == 1;
    }
}
