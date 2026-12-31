using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using static HM30.Localization;

namespace HM30;

internal static class Localization
{
    internal static readonly Dictionary<string, string> Names = new Dictionary<string, string> {
        ["en"]="English", ["uk"]="Українська", ["de"]="Deutsch", ["es"]="Español",
        ["fr"]="Français", ["it"]="Italiano", ["pl"]="Polski", ["pt"]="Português",
        ["ru"]="Русский", ["tr"]="Türkçe", ["ja"]="日本語", ["ko"]="한국어",
        ["zh-Hans"]="简体中文", ["zh-Hant"]="繁體中文"
    };

    internal static readonly string VersionLabel = typeof(Localization).Assembly.GetName().Version.ToString(3);
    static readonly Dictionary<string,string> English = Read("en");
    internal static Dictionary<string,string> Texts { get; private set; } = English;
    static readonly string FileName = Path.Combine(Startup.Data, "language.txt");

    internal static string Resolve(string name)
    {
        string[] parts = name.Replace('_','-').ToLowerInvariant().Split('-');
        if (parts[0] == "zh")
        {
            if (parts.Contains("hans")) return "zh-Hans";
            if (parts.Any(p => p == "hant" || p == "tw" || p == "mo" || p == "hk" || p == "cht"))
                return "zh-Hant";
            return "zh-Hans";
        }
        return Names.ContainsKey(parts[0]) ? parts[0] : "en";
    }

    internal static string Preference()
    {
        try {
            if (File.Exists(FileName))
            {
                string choice = File.ReadAllText(FileName).Trim();
                if (Names.ContainsKey(choice)) return choice;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return "";
    }

    internal static void SaveChoice(string code)
    {
        try { File.WriteAllText(FileName, code); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static Dictionary<string,string> Read(string code)
    {
        var table = new Dictionary<string,string>();
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream("language." + code);
        if (stream == null) return table;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is string line)
        {
            int pos = line.IndexOf('=');
            if (pos > 0) table.Add(line.Substring(0, pos), line.Substring(pos+1).Replace(@"\n", "\n"));
        }
        return table;
    }

    internal static void Load(string code, ResourceDictionary resources)
    {
        Texts = new Dictionary<string, string>(English);
        if (code != "en")
            foreach (var text in Read(code)) Texts[text.Key] = text.Value;
        foreach (var text in Texts) resources["UI." + text.Key] = text.Value;
        foreach (var hint in new[] { "CheckCamera", "CheckAir", "CheckGround", "CheckNetwork", "Interrupted", "NoStream" })
            resources["UI.Retry." + hint] = T(hint) + " " + T("RetrySoon");
    }

    internal static string T(string key, params object[] args)
    {
        var text = Texts[key];
        return args.Length == 0 ? text : string.Format(text,args);
    }
}

public partial class Viewer
{
    readonly string windowsLanguage = Resolve(CultureInfo.CurrentUICulture.Name);

    static void Message(TextBlock block, string key) =>
        block.SetResourceReference(TextBlock.TextProperty, "UI." + key);

    void InitializeLanguages()
    {
        string pref = Preference();
        Languages.Items.Add(new ComboBoxItem { Tag = "" });
        foreach (var language in Names)
            Languages.Items.Add(new ComboBoxItem { Tag = language.Key, Content = language.Value });
        Languages.SelectedItem = Languages.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag == pref);
        ChangeLanguage(pref);
        Languages.SelectionChanged += (_,_) => {
            if (!(Languages.SelectedItem is ComboBoxItem choice)) return;
            string code = (string)choice.Tag;
            ChangeLanguage(code);
            SaveChoice(code);
        };
    }

    void ChangeLanguage(string preference)
    {
        string next = preference == "" ? windowsLanguage : preference;
        Localization.Load(next, Resources);
        Language = XmlLanguage.GetLanguage(next);
        var system = windowsLanguage.StartsWith("zh") ? Names[windowsLanguage] : windowsLanguage.ToUpperInvariant();
        ((ComboBoxItem)Languages.Items[0]).Content = T("Automatic") + " · " + system;
        Languages.ToolTip = T("Language");
        if (session != null && active == null && checkingHost != null)
            Hint.Text = Instruction.Text = T("Checking", checkingHost);
        if (lastPings != null) DisplayPings(lastPings);
        Toast.Visibility = Visibility.Collapsed;
        if (active != null) Status.Text = T("Live") + "  ·  " + transport;
        if (shownSettings != null && Settings.Visibility == Visibility.Visible)
            DeviceInfo.Text = shownSettings.Description;
        if (recordState >= 0) DisplayRecorder(recordState);
        if (outcomeKey != null) Outcome.Text = T(outcomeKey, outcomeHost);
        Connect.Content = T(session == null ? "Connect" : "Stop");
        Levels();
    }
}
