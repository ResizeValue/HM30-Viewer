using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace HM30;

internal enum LinkMode { Auto, Direct, Router, Wifi }

internal sealed class LinkAdapter
{
    internal Guid Id;
    internal string Name;
    internal uint Index;
    internal bool Up, Wifi, Local, Virtual, GatewayOnline;
    internal string Gateway, RoutedVia;

    internal static LinkAdapter[] List()
    {
        var routes = IpRoutes.Table();
        return NetworkInterface.GetAllNetworkInterfaces().Select(n => {
            try
            {
                bool wifi = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                if (!wifi && n.NetworkInterfaceType != NetworkInterfaceType.Ethernet &&
                    n.NetworkInterfaceType != NetworkInterfaceType.GigabitEthernet) return null;
                if (!n.Supports(NetworkInterfaceComponent.IPv4) || !Guid.TryParse(n.Id, out var id)) return null;
                var props = n.GetIPProperties();
                uint index = (uint)props.GetIPv4Properties().Index;
                var ips = props.UnicastAddresses.Where(i => i.Address.AddressFamily == AddressFamily.InterNetwork &&
                    i.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred).ToArray();
                var via = routes.Where(r => r.Index == index && r.Prefix >= 16 && r.Prefix <= 24 &&
                    r.Gateway.Value != 0 && r.Covers(Network.A)).OrderByDescending(r => r.Prefix)
                    .ThenBy(r => r.Metric).FirstOrDefault();
                return new LinkAdapter {
                    Name = n.Name, Id = id, Index = index, Wifi = wifi,
                    Virtual = new[]{"virtual","hyper-v","vmware","wsl","tap-","loopback","vpn","docker","vethernet"}
                        .Any(x => (n.Name + " " + n.Description).IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0),
                    Up = n.OperationalStatus == OperationalStatus.Up,
                    Local = ips.Any(i => i.Address.ToString().StartsWith("192.168.144.", StringComparison.Ordinal)),
                    Gateway = props.GatewayAddresses.Select(g => g.Address)
                        .FirstOrDefault(g => g.AddressFamily == AddressFamily.InterNetwork && !g.Equals(IPAddress.Any))?.ToString(),
                    RoutedVia = via.Gateway.Value == 0 ? null : via.Gateway.ToString()
                };
            }
            catch (NetworkInformationException) { return null; }
        }).Where(a => a != null).OrderByDescending(a => a.Up).ThenBy(a => a.Virtual).ThenBy(a => a.Index).ToArray();
    }
}

internal sealed class LinkPlan
{
    internal readonly LinkMode Mode;
    internal readonly LinkAdapter Adapter;
    internal readonly string Hop;
    internal bool AddAddress => Mode == LinkMode.Direct && !Adapter.Local;
    internal const string OnLink = "0.0.0.0";

    LinkPlan(LinkMode mode, LinkAdapter adapter, string hop = OnLink)
    {
        Mode = mode; Adapter = adapter; Hop = hop;
    }

    internal static bool Accepts(LinkMode mode, LinkAdapter a) =>
        mode == LinkMode.Router || (mode == LinkMode.Wifi ? a.Wifi : !a.Wifi);

    internal static LinkPlan Choose(LinkMode mode, Guid preferred, LinkAdapter[] adapters)
    {
        var items = adapters.Where(a => a.Up && (preferred == Guid.Empty ? !a.Virtual : a.Id == preferred));
        if (mode == LinkMode.Auto)
        {
            var local = items.FirstOrDefault(a => a.Local);
            if (local != null) return new LinkPlan(local.Wifi ? LinkMode.Wifi : LinkMode.Direct, local);
            var routed = items.FirstOrDefault(a => a.RoutedVia != null && a.GatewayOnline);
            if (routed != null) return new LinkPlan(LinkMode.Router, routed, routed.RoutedVia);
            var ethernet = items.Where(a => !a.Wifi).ToArray();
            return ethernet.Length == 1 ? new LinkPlan(LinkMode.Direct, ethernet[0]) : null;
        }
        var candidates = items.Where(a => Accepts(mode, a));
        if (mode == LinkMode.Router)
        {
            var router = candidates.OrderByDescending(a => a.RoutedVia != null)
                .ThenByDescending(a => a.Local).FirstOrDefault(a => a.RoutedVia != null || a.Local || a.Gateway != null);
            if (router == null) return null;
            return new LinkPlan(mode, router, router.RoutedVia ?? (router.Local ? OnLink : router.Gateway));
        }
        var nic = candidates.OrderByDescending(a => a.Local).FirstOrDefault();
        return nic == null || (mode == LinkMode.Wifi && !nic.Local) ? null : new LinkPlan(mode, nic);
    }

    internal bool HasRoutes()
    {
        var rows = IpRoutes.Table();
        if (AddAddress && !rows.Any(r => r.Index == Adapter.Index && r.Prefix == 32 &&
            r.Destination.ToString() == IpRoutes.DirectAddress)) return false;
        return IpRoutes.Hosts.All(host => rows.Any(r => r.Prefix == 32 &&
            r.Destination.ToString() == host && r.Index == Adapter.Index && r.Gateway.ToString() == Hop));
    }

    internal bool Matches(string host)
    {
        var route = IpRoutes.Best(host, out var local);
        return route.Index == Adapter.Index && route.Gateway.ToString() == Hop &&
            (Hop != OnLink || local.StartsWith("192.168.144.", StringComparison.Ordinal));
    }

    internal static string Missing(LinkMode mode) =>
        mode == LinkMode.Wifi ? "NoWifi" : mode == LinkMode.Router ? "NoRouter" : "NoCable";
}

internal sealed class LinkPreference
{
    internal static string FileName = Path.Combine(Startup.Data, "connection.txt");
    internal LinkMode Mode;
    internal Guid Adapter;

    internal static LinkPreference Load()
    {
        try
        {
            string[] lines = File.ReadAllLines(FileName);
            if (lines.Length == 2 && Enum.TryParse(lines[0], out LinkMode mode) &&
                Enum.IsDefined(typeof(LinkMode), mode) && Guid.TryParse(lines[1], out var id))
                return new LinkPreference { Mode = mode, Adapter = mode == LinkMode.Auto ? Guid.Empty : id };
        }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
        return new LinkPreference();
    }

    internal void Save()
    {
        try { File.WriteAllLines(FileName, new[]{ Mode.ToString(), Adapter.ToString("D") }); }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
    }
}
