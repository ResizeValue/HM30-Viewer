using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace HM30;

internal sealed class LinkLease
{
    internal const int CleanupFailed = 60001;
    readonly EventWaitHandle release;
    readonly Process helper;
    internal readonly LinkPlan Plan;
    internal bool Alive => !helper.HasExited;

    LinkLease(EventWaitHandle release, Process helper, LinkPlan plan)
    {
        this.release = release; this.helper = helper; Plan = plan;
    }

    static string Ticket(Guid id) => @"Local\HM30.Link." + id.ToString("N");

    internal static LinkLease Open(LinkPlan plan, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        string name = Ticket(id);
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".ready");
        var release = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".stop");
        Process child = null;
        try
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            var start = new ProcessStartInfo(exe,
                $"--hm30-link {id:N} {Process.GetCurrentProcess().Id} {plan.Mode} {plan.Adapter.Id:N} {plan.Hop}") {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
            };
            child = Process.Start(start);
            var timer = Stopwatch.StartNew();
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (child.HasExited) throw new Win32Exception(child.ExitCode);
                if (ready.WaitOne(100)) return new LinkLease(release, child, plan);
                if (timer.ElapsedMilliseconds > 20000) throw new Win32Exception(1460);
            }
        }
        catch
        {
            release.Set();
            bool failed = child != null && (!child.WaitForExit(14000) || child.ExitCode == CleanupFailed);
            child?.Dispose();
            release.Dispose();
            if (failed) throw new Win32Exception(CleanupFailed);
            throw;
        }
    }

    internal Task<bool> CloseAsync()
    {
        release.Set();
        return Task.Run(() => {
            using (release)
            using (helper)
                return helper.WaitForExit(14000) && helper.ExitCode == 0;
        });
    }

    internal static int Serve(string[] args)
    {
        if (args.Length != 6 || !Guid.TryParseExact(args[1], "N", out var id) ||
            !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ||
            !Enum.TryParse(args[3], out LinkMode mode) || !Enum.IsDefined(typeof(LinkMode), mode) ||
            mode == LinkMode.Auto || !Guid.TryParseExact(args[4], "N", out var adapter) || adapter == Guid.Empty)
            return 87;
        var changes = new IpRoutes.Changes();
        int result = 0;
        try
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                return 740;
            using var parent = Process.GetProcessById(pid);
            if (parent.SessionId != Process.GetCurrentProcess().SessionId ||
                !string.Equals(parent.MainModule.FileName, Assembly.GetExecutingAssembly().Location,
                    StringComparison.OrdinalIgnoreCase)) return 5;
            using var ready = EventWaitHandle.OpenExisting(Ticket(id) + ".ready");
            using var release = EventWaitHandle.OpenExisting(Ticket(id) + ".stop");
            var plan = LinkPlan.Choose(mode, adapter, LinkAdapter.List());
            if (plan == null || plan.Hop != args[5]) return 1231;
            if (parent.HasExited || release.WaitOne(0)) return 1223;
            changes.Apply(plan);
            ready.Set();
            while (!release.WaitOne(450) && !parent.HasExited) {}
        }
        catch (Win32Exception ex) { result = ex.NativeErrorCode; }
        catch (Exception) { result = 87; }
        finally { if (!changes.Revert()) result = CleanupFailed; }
        return result;
    }
}
