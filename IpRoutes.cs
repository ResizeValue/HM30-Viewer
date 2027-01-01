using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace HM30;

// Native IPv4 rows in the x64 Windows IP Helper ABI. SOCKADDR_INET occupies 28 bytes.
internal static class IpRoutes
{
    internal const string DirectAddress = "192.168.144.111";
    internal static readonly string[] Hosts = {"192.168.144.12", "192.168.144.11", Network.A, Network.B};
    const string Lib = "iphlpapi.dll";
    const ushort IPv4 = 2;

    [StructLayout(LayoutKind.Explicit, Size=28)]
    internal struct Address
    {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(4)] public uint Value;
        internal static Address Parse(string ip) => new Address {
            Family = IPv4, Value = BitConverter.ToUInt32(IPAddress.Parse(ip).GetAddressBytes(), 0)
        };
        public override string ToString() => new IPAddress(BitConverter.GetBytes(Value)).ToString();
    }

    [StructLayout(LayoutKind.Explicit, Size=104)]
    internal struct Route
    {
        [FieldOffset(0)] public ulong Luid;
        [FieldOffset(8)] public uint Index;
        [FieldOffset(12)] public Address Destination;
        [FieldOffset(40)] public byte Prefix;
        [FieldOffset(44)] public Address Gateway;
        [FieldOffset(84)] public uint Metric;
        [FieldOffset(88)] public uint Protocol;

        internal bool Covers(string ip)
        {
            if (Prefix > 32) return false;
            var a = BitConverter.GetBytes(Destination.Value);
            var b = IPAddress.Parse(ip).GetAddressBytes();
            for (int i = 0; i < Prefix; i++)
                if (((a[i / 8] ^ b[i / 8]) & (128 >> (i % 8))) != 0) return false;
            return true;
        }
    }

    [StructLayout(LayoutKind.Explicit, Size=80)]
    struct Unicast
    {
        [FieldOffset(0)] public Address Address;
        [FieldOffset(32)] public ulong Luid;
        [FieldOffset(40)] public uint Index;
        [FieldOffset(60)] public byte Prefix;
        [FieldOffset(64)] public int DadState;
        [FieldOffset(72)] public long Created;
    }

    [DllImport(Lib)] static extern int GetIpForwardTable2(ushort family, out IntPtr table);
    [DllImport(Lib)] static extern void FreeMibTable(IntPtr table);
    [DllImport(Lib)] static extern int GetBestRoute2(IntPtr luid, uint index, IntPtr from, ref Address target, uint flags, out Route route, out Address source);
    [DllImport(Lib)] static extern void InitializeIpForwardEntry(out Route row);
    [DllImport(Lib)] static extern int CreateIpForwardEntry2(ref Route row);
    [DllImport(Lib)] static extern int DeleteIpForwardEntry2(ref Route row);
    [DllImport(Lib)] static extern void InitializeUnicastIpAddressEntry(out Unicast row);
    [DllImport(Lib)] static extern int CreateUnicastIpAddressEntry(ref Unicast row);
    [DllImport(Lib)] static extern int GetUnicastIpAddressEntry(ref Unicast row);
    [DllImport(Lib)] static extern int DeleteUnicastIpAddressEntry(ref Unicast row);
    [DllImport(Lib)] static extern int ConvertInterfaceGuidToLuid(ref Guid guid, out ulong luid);

    static void Check(int code)
    {
        if (code != 0) throw new Win32Exception(code);
    }

    internal static Route[] Table()
    {
        Check(GetIpForwardTable2(IPv4, out var table));
        try
        {
            int count = Marshal.ReadInt32(table);
            var rows = new Route[count];
            for (int i = 0; i < count; i++)
                rows[i] = Marshal.PtrToStructure<Route>(IntPtr.Add(table, 8 + i * Marshal.SizeOf<Route>()));
            return rows;
        }
        finally { FreeMibTable(table); }
    }

    internal static Route Best(string ip, out string local)
    {
        var address = Address.Parse(ip);
        int result = GetBestRoute2(IntPtr.Zero, 0, IntPtr.Zero, ref address, 0, out var row, out var source);
        local = result == 0 ? source.ToString() : "";
        return result == 0 ? row : default;
    }

    internal sealed class Changes
    {
        readonly Stack<Route> routes = new Stack<Route>();
        Unicast address;
        bool added;

        internal void Apply(LinkPlan plan)
        {
            var guid = plan.Adapter.Id;
            Check(ConvertInterfaceGuidToLuid(ref guid, out var luid));
            var existing = Table();
            if (existing.Any(r => r.Prefix == 32 && Hosts.Contains(r.Destination.ToString()) &&
                (r.Luid != luid || r.Gateway.ToString() != plan.Hop))) throw new Win32Exception(5010);
            if (plan.AddAddress)
            {
                InitializeUnicastIpAddressEntry(out address);
                address.Luid = luid;
                address.Address = Address.Parse(DirectAddress);
                address.Prefix = 32;
                Check(CreateUnicastIpAddressEntry(ref address));
                added = true;
                for (int i = 0; i < 40; i++)
                {
                    Check(GetUnicastIpAddressEntry(ref address));
                    if (address.DadState == 4) break;
                    if (address.DadState == 2) throw new Win32Exception(5010);
                    Thread.Sleep(250);
                }
                if (address.DadState != 4) throw new Win32Exception(1460);
            }
            foreach (string host in Hosts)
            {
                if (existing.Any(r => r.Prefix == 32 && r.Destination.ToString() == host)) continue;
                InitializeIpForwardEntry(out var row);
                row.Luid = luid;
                row.Destination = Address.Parse(host);
                row.Prefix = 32;
                row.Gateway = Address.Parse(plan.Hop);
                row.Metric = 5;
                row.Protocol = 3;
                Check(CreateIpForwardEntry2(ref row));
                routes.Push(row);
            }
            if (!plan.HasRoutes()) throw new Win32Exception(1232);
        }

        static bool Removed(int code) => code == 0 || code == 1168 || code == 2;

        internal bool Revert()
        {
            bool ok = true;
            while (routes.Count > 0)
            {
                var route = routes.Pop();
                ok &= Removed(DeleteIpForwardEntry2(ref route));
            }
            if (added)
            {
                var current = address;
                int result = GetUnicastIpAddressEntry(ref current);
                if (result == 0 && (address.Created == 0 || address.Created == current.Created))
                    ok &= Removed(DeleteUnicastIpAddressEntry(ref address));
                else ok &= Removed(result);
                added = false;
            }
            return ok;
        }
    }
}
