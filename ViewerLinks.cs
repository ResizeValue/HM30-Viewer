using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using static HM30.Localization;

namespace HM30;

internal sealed class LinkProblem : Exception
{
    internal LinkProblem(string message) : base(message) { }
}

public partial class Viewer
{
    readonly LinkPreference selection = LinkPreference.Load();
    LinkLease lease;
    LinkPlan chosen;
    bool closing, linkError, diagnosing, restoreRequested, populating;
    string[] modeKeys = { "Automatic", "DirectLink", "RouterLink", "WirelessLink" };

    void InitializeLinks()
    {
        ModeBox.SelectedIndex = (int)selection.Mode;
        PopulateInterfaces();
        ModeBox.SelectionChanged += (_, _) => {
            if (ModeBox.SelectedIndex < 0) return;
            selection.Mode = (LinkMode)ModeBox.SelectedIndex;
            selection.Adapter = Guid.Empty;
            PopulateInterfaces();
            SaveMode();
        };
        NicBox.DropDownOpened += (_, _) => PopulateInterfaces();
        NicBox.SelectionChanged += (_, _) => {
            if (populating || !(NicBox.SelectedItem is ComboBoxItem item)) return;
            selection.Adapter = (Guid)item.Tag;
            SaveMode();
        };
    }

    void SaveMode()
    {
        selection.Save();
        linkError = false;
        UpdateRoute();
        Message(Hint, "ModeHelp");
    }

    void PopulateInterfaces()
    {
        NicPanel.Visibility = ShowIf(selection.Mode != LinkMode.Auto);
        if (selection.Mode == LinkMode.Auto) return;
        populating = true;
        try
        {
            NicBox.Items.Clear();
            var auto = new ComboBoxItem { Tag = Guid.Empty };
            auto.SetResourceReference(ContentControl.ContentProperty, "UI.Automatic");
            NicBox.Items.Add(auto);
            NicBox.SelectedIndex = 0;
            foreach (var nic in LinkAdapter.List().Where(n => LinkPlan.Accepts(selection.Mode, n)))
            {
                var item = new ComboBoxItem { Content = nic.Name, Tag = nic.Id };
                NicBox.Items.Add(item);
                if (nic.Id == selection.Adapter) NicBox.SelectedItem = item;
            }
            if (selection.Adapter != Guid.Empty && NicBox.SelectedIndex == 0)
            {
                var unavailable = new ComboBoxItem { Tag = selection.Adapter, IsEnabled = false };
                unavailable.SetResourceReference(ContentControl.ContentProperty, "UI.LinkDown");
                NicBox.Items.Add(unavailable);
                NicBox.SelectedItem = unavailable;
            }
        }
        catch (Win32Exception e) { Message(Hint, "CheckNetwork"); Hint.ToolTip = e.Message; }
        finally { populating = false; }
    }

    void ShowLinkFailure(string error)
    {
        linkError = true;
        detail = error;
        Idle("OpenError", null, false);
        Hint.Text = error;
    }

    void RestoreNetwork(object sender, RoutedEventArgs e)
    {
        if (session == null || lease == null) return;
        restoreRequested = true;
        Restore.IsEnabled = Connect.IsEnabled = false;
        session.Cancel();
    }

    async Task<bool> ReleaseLink()
    {
        var held = lease;
        chosen = null;
        lease = null;
        Restore.Visibility = RouteInfo.Visibility = Visibility.Collapsed;
        RouteInfo.Text = "";
        if (held == null) return true;
        bool ok = await held.CloseAsync();
        Adapter.Text = Network.Route(Network.A);
        return ok;
    }

    async Task<bool> PrepareLink(Uri[] uris, bool tryAlternative, CancellationToken stop)
    {
        if (!IpRoutes.Hosts.Contains(uris[0].Host))
        {
            if (selection.Mode != LinkMode.Auto) throw new LinkProblem(T("CustomAuto"));
            return true;
        }
        try
        {
            if (lease != null)
            {
                var stillThere = LinkAdapter.List().FirstOrDefault(a => a.Id == lease.Plan.Adapter.Id);
                if (stillThere != null && !stillThere.Up && selection.Mode != LinkMode.Auto) return false;
                if (stillThere != null && stillThere.Up && lease.Alive && lease.Plan.HasRoutes()) return true;
                if (!await ReleaseLink()) throw new LinkProblem(T("LinkRestoreFailed"));
                if (selection.Mode == LinkMode.Auto) return true;
            }
            bool automatic = selection.Mode == LinkMode.Auto;
            chosen = null;
            if (automatic && !tryAlternative) return true;
            if (automatic)
            {
                var pings = await Task.WhenAll(Network.PingUnit(12), Network.PingUnit(11));
                if (pings.Any(p => p.HasValue)) return true;
            }
            stop.ThrowIfCancellationRequested();
            var adapters = await Task.Run(LinkAdapter.List, stop);
            if (automatic)
                await Task.WhenAll(adapters.Where(a => a.Up && !a.Virtual && a.RoutedVia != null)
                    .Select(async a => { a.GatewayOnline = (await Network.PingAddress(a.RoutedVia)).HasValue; }));
            var plan = LinkPlan.Choose(selection.Mode, selection.Adapter, adapters);
            if (plan == null) return automatic;
            chosen = plan;
            if (!plan.AddAddress && uris.Any(uri => plan.Matches(uri.Host))) return true;
            stop.ThrowIfCancellationRequested();
            var name = T(modeKeys[(int)plan.Mode]) + " · " + plan.Adapter.Name;
            if (MessageBox.Show(this, T("LinkPermission", name), T("LinkMode"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                throw new LinkProblem(T("LinkDenied"));
            Message(Instruction, "LinkProbing");
            lease = await Task.Run(() => LinkLease.Open(plan, stop), stop);
            stop.ThrowIfCancellationRequested();
            Restore.IsEnabled = true;
            Restore.Visibility = RouteInfo.Visibility = Visibility.Visible;
            Message(RouteInfo, "LinkTemp");
            CheckUnits();
            return true;
        }
        catch (Win32Exception e)
        {
            throw new LinkProblem(e.NativeErrorCode switch {
                1223 => T("LinkDenied"), 5010 or 183 => T("LinkConflict"),
                LinkLease.CleanupFailed => T("LinkRestoreFailed"), _ => T("LinkError", e.NativeErrorCode)
            });
        }
    }

    async void DiagnoseNetwork(object sender, RoutedEventArgs e)
    {
        if (diagnosing) return;
        Uri[] uris;
        try { uris = Network.Streams(SourceBox.SelectedIndex, Custom.Text.Trim()); }
        catch (FormatException) { Message(Hint, "BadUrl"); return; }
        diagnosing = true;
        Diagnose.IsEnabled = false;
        Diagnose.Content = T("LinkProbing");
        try
        {
            var cameras = uris.GroupBy(u => u.Host).Select(g => g.First()).ToArray();
            var ports = cameras.Select(c => active?.Host == c.Host
                ? Task.FromResult(true) : Network.Available(c, CancellationToken.None)).ToArray();
            bool standard = Units.Visibility == Visibility.Visible;
            var pings = standard ? await Task.WhenAll(Network.PingUnit(12), Network.PingUnit(11)) : null;
            var result = await Task.WhenAll(ports);
            if (closing) return;
            var adapters = LinkAdapter.List();
            var panel = new StackPanel { Margin = new Thickness(22) };
            void Row(string label, string value, bool? ok = null)
            {
                var block = new TextBlock { Text = label + "    " + value, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 5, 0, 5), Foreground = ok == true ? (Brush)Resources["Mint"] :
                        ok == false ? Brushes.SandyBrown : Foreground };
                panel.Children.Add(block);
            }
            Row(T("LinkMode"), T(modeKeys[(int)selection.Mode]));
            foreach (var nic in adapters.Where(a => !a.Virtual && (a.Up || a.Id == selection.Adapter || !a.Wifi)))
                Row(nic.Name, T(nic.Up ? "LinkReady" : "LinkDown"), nic.Up);
            if (pings != null)
            {
                for (int i = 0; i < 2; i++)
                    Row(T(i == 0 ? "Ground" : "Air"), pings[i].HasValue
                        ? pings[i].Value + " " + T("Ms") : T("NoReply"), pings[i].HasValue);
            }
            for (int i = 0; i < cameras.Length; i++)
            {
                var uri = cameras[i];
                var route = IpRoutes.Best(uri.Host, out var local);
                string hop = route.Gateway.Value == 0 ? "" : " → " + route.Gateway;
                Row(T("LinkCurrent"), (adapters.FirstOrDefault(a => a.Index == route.Index)?.Name ?? "") +
                    "  " + local + hop + " → " + uri.Host);
                Row(T("LinkCamera") + " " + (uri.Port < 0 ? 554 : uri.Port), T(result[i] ? "LinkReady" : "NoReply"), result[i]);
            }
            Row(T("LinkVideo"), active == null ? T(session == null ? "LinkNotTested" : "NoVideo") :
                frame.PixelWidth + " × " + frame.PixelHeight + " · " + transport, active == null ? (bool?)null : true);
            if (lease != null) Row(T("LinkTemp"), lease.Plan.Adapter.Name, true);
            var dialog = new Window { Owner = this, Title = T("RunDiagnostics"), Width = 490,
                Background = Sidebar.Background, Foreground = Foreground, FontSize = 14, Resources = Resources,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height,
                MaxHeight = SystemParameters.WorkArea.Height * .9,
                Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            panel.Children.Add(new Button { Content = "OK", IsCancel = true, Margin = new Thickness(0,14,0,0) });
            dialog.ShowDialog();
        }
        catch (Exception ex) { if (!closing) Notify(ex.Message); }
        finally
        {
            diagnosing = false;
            Diagnose.IsEnabled = true;
            Diagnose.SetResourceReference(ContentControl.ContentProperty, "UI.RunDiagnostics");
        }
    }
}
