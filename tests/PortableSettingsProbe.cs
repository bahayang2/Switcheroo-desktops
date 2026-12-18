using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Serialization;
using Switcheroo;
using Switcheroo.Core.Highlighting;

internal static class PortableSettingsProbe
{
    private static readonly SettingsContext Context = new SettingsContext();
    private static string _active;
    private static string _backup;

    internal static int Run(string[] args)
    {
        if (args.Length == 2 && args[0] == "--verify-deployed")
        {
            try
            {
                Call(null, "VerifyFile", args[1]);
                Console.WriteLine("PASS: deployed settings use the supported portable format");
                return 0;
            }
            catch (Exception)
            {
                Console.Error.WriteLine("FAIL: deployed format could not be validated (details omitted)");
                return 1;
            }
        }

        var directory = Path.Combine(Path.GetTempPath(), "SwitcherooSettingsProbe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            _active = Path.Combine(directory, "probe.settings");
            _backup = _active + ".bak";
            var original = Provider("first-pc");
            Check((int)Read(original, "HotKey") == 32 && !Directory.EnumerateFiles(directory).Any(),
                "First read supplies defaults without writing");
            var pins = new StringCollection { "One", "Two & <3>" };
            var rules = new List<HighlightRule> {
                new HighlightRule { Name = "First", Argument = "One", Marker = "\U0001F6A9", MatchType = Switcheroo.Core.Highlighting.MatchType.ProcessName }
            };
            string highlight = Serialize(rules);
            original.SetPropertyValues(Context, new SettingsPropertyValueCollection {
                Value("PinnedProcesses", pins), Value("HighlightRules", highlight), Value("HotKey", 65),
                Value("Ctrl", true), Value("RunAsAdmin", true)
            });
            Check(State(original, "LastSaveError") == null && !File.Exists(_backup), "First actual save should publish primary");
            var first = File.ReadAllBytes(_active);
            Save(original, "HotKey", 66);
            Check(first.SequenceEqual(File.ReadAllBytes(_backup)), "Second save should rotate last good");
            Check((int)Read(Provider("first-pc"), "HotKey") == 66, "Reload sees saved hotkey");
            var beforeBadSave = File.ReadAllBytes(_active);
            Save(original, "HotKey", 66);
            Check(State(original, "LastSaveError") == null && beforeBadSave.SequenceEqual(File.ReadAllBytes(_active)) &&
                first.SequenceEqual(File.ReadAllBytes(_backup)), "Identical saves should not rotate backup");
            Save(original, "UserWidth", double.NaN);
            Check(State(original, "LastSaveError") != null && beforeBadSave.SequenceEqual(File.ReadAllBytes(_active)) &&
                first.SequenceEqual(File.ReadAllBytes(_backup)), "Invalid candidate cannot change primary or backup");

            var expectedExport = Path.Combine(directory, "export.settings");
            Call(original, "ExportSettings", expectedExport);
            var exported = File.ReadAllBytes(expectedExport);
            MustFail(() => Call(original, "ExportSettings", expectedExport));
            Check(exported.SequenceEqual(File.ReadAllBytes(expectedExport)), "Export cannot overwrite");
            foreach (var reserved in new[] { _active, _backup, _active + ".pending", _active + ".corrupt-test", _active + ".tmp-test" })
            {
                MustFail(() => Call(original, "ExportSettings", reserved));
                MustFail(() => Call(original, "ImportSettings", reserved));
            }
            Check(!File.Exists(_active + ".pending") && first.SequenceEqual(File.ReadAllBytes(_backup)),
                "Reserved paths remain untouched");

            var corruptText = "<settings><bad";
            File.WriteAllText(_active, corruptText);
            var recovering = Provider("first-pc");
            Check(State(recovering, "RecoveryNotice") != null && (bool)State(recovering, "CanRestoreBackup") &&
                State(recovering, "WriteBlockReason") != null, "Recovering should expose backup and read-only status");
            Check((int)Read(recovering, "HotKey") == 65, "Malformed primary falls back to last good");
            Save(recovering, "HotKey", 90);
            Check(State(recovering, "LastSaveError") != null && File.ReadAllText(_active) == corruptText &&
                first.SequenceEqual(File.ReadAllBytes(_backup)), "Fallback startup and stale save change neither file");
            Call(recovering, "RestoreBackup");
            Check(first.SequenceEqual(File.ReadAllBytes(_backup)), "Restore keeps last good");
            Check(File.ReadAllText(Directory.GetFiles(directory, "*.corrupt-*").Single()) == corruptText,
                "Explicit restore archives exact corrupt primary");
            Save(recovering, "HotKey", 91);
            Check(State(recovering, "LastSaveError") != null && (int)Read(Provider("first-pc"), "HotKey") == 65,
                "Post-restore stale save cannot overwrite replacement");

            var invalid = Path.Combine(directory, "invalid.settings");
            var current = File.ReadAllBytes(_active);
            var receiver = Provider("second-pc");
            foreach (var xml in new[]
            {
                "<other/>",
                "<!DOCTYPE settings [<!ELEMENT settings ANY>]><settings/>",
                "<settings><localSettings><one/><two/></localSettings></settings>",
                "<settings>" + string.Concat(Enumerable.Repeat("<a>", 32)) +
                    string.Concat(Enumerable.Repeat("</a>", 32)) + "</settings>",
                SettingsXml("Ctrl", "typo"),
                SettingsXml("PinnedProcesses", "<!DOCTYPE ArrayOfString [<!ELEMENT ArrayOfString ANY>]><ArrayOfString/>"),
                SettingsXml("PinnedProcesses", "<ArrayOfString><unexpected /></ArrayOfString>"),
                SettingsXml("PinnedProcesses", "<ArrayOfString>unexpected</ArrayOfString>"),
                SettingsXml("HighlightRules", "<ArrayOfHighlightRule><HighlightRule><MatchType>Invalid</MatchType></HighlightRule></ArrayOfHighlightRule>"),
                SettingsXml("HighlightRules", "<ArrayOfHighlightRule><HighlightRule /></ArrayOfHighlightRule><other />"),
                SettingsXml("HighlightRules", new string('x', 4 * 1024 * 1024))
            })
            {
                File.WriteAllText(invalid, xml);
                MustFail(() => Call(receiver, "ImportSettings", invalid));
                Check(current.SequenceEqual(File.ReadAllBytes(_active)) && first.SequenceEqual(File.ReadAllBytes(_backup)),
                    "Rejected import must preserve primary and backup");
            }
            Call(receiver, "ImportSettings", expectedExport);
            Check(State(receiver, "WriteBlockReason") != null && (int)Read(receiver, "HotKey") == 32,
                "Import is not applied in the running session");
            Save(receiver, "HotKey", 92);
            Check(State(receiver, "LastSaveError") != null, "Post-import save should be blocked");
            var restarted = Provider("second-pc");
            Check((int)Read(restarted, "HotKey") == 66 && (bool)Read(restarted, "Ctrl") &&
                !(bool)Read(restarted, "RunAsAdmin"), "Cross-PC import preserves hotkey but cannot enable elevation");
            Check(((StringCollection)Read(restarted, "PinnedProcesses")).Cast<string>().SequenceEqual(pins.Cast<string>()) &&
                (string)Read(restarted, "HighlightRules") == highlight.Replace("\r\n", "\n"),
                "Pin and highlighting data survive cross-PC migration");

            File.Delete(_backup);
            File.WriteAllText(_active, corruptText);
            var noBackup = Provider("second-pc");
            Check(State(noBackup, "RecoveryNotice") != null && !(bool)State(noBackup, "CanRestoreBackup") &&
                (int)Read(noBackup, "HotKey") == 32, "No valid backup uses defaults read-only");
            Save(noBackup, "HotKey", 93);
            Check(File.ReadAllText(_active) == corruptText && !File.Exists(_backup), "Defaults never overwrite corruption");

            File.WriteAllBytes(_backup, first);
            File.Delete(_active);
            var missingPrimary = Provider("first-pc");
            Check((int)Read(missingPrimary, "HotKey") == 65 && State(missingPrimary, "WriteBlockReason") != null &&
                !File.Exists(_active), "Missing primary with a backup also recovers without writing");
            CheckLockedSave(first);
            Check(!Directory.EnumerateFiles(directory, "*.tmp-*").Any(), "Temporary files cleaned after successes and failures");
            Console.WriteLine("PASS: portable settings atomic write, recovery, validated/guarded transfer, and restart behavior");
            return 0;
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static void CheckLockedSave(byte[] original)
    {
        File.WriteAllBytes(_active, original);
        var next = new XmlDocument();
        next.LoadXml(SettingsXml("HotKey", "67"));
        bool blockOnce = true;
        Call(null, "Commit", _active, next, (Action<string>)(temporary =>
        {
            // A sync reader releases the staged file after the first Windows sharing violation.
            using var reader = blockOnce ? File.OpenRead(temporary) : null;
            blockOnce = false;
            File.Replace(temporary, _active, _backup);
        }));
        var saved = File.ReadAllBytes(_active);
        var provider = Provider("testpc");
        Check((int)Read(provider, "HotKey") == 67 && original.SequenceEqual(File.ReadAllBytes(_backup)),
            "A brief reader on the staged file must not lose the change or the last good backup");

        using (File.OpenRead(_active))
            Save(provider, "HotKey", 68);
        Check(State(provider, "LastSaveError") != null && saved.SequenceEqual(File.ReadAllBytes(_active)) &&
            original.SequenceEqual(File.ReadAllBytes(_backup)), "A persistent lock must report failure and preserve both files");
    }

    private static string SettingsXml(string name, string value)
    {
        var document = new XmlDocument();
        document.LoadXml("<settings><localSettings><testpc><setting /></testpc></localSettings></settings>");
        var setting = (XmlElement)document.SelectSingleNode("//setting");
        setting.SetAttribute("name", name);
        setting.InnerText = value;
        return document.OuterXml;
    }

    private static string Serialize<T>(T value)
    {
        using (var writer = new StringWriter())
        {
            new XmlSerializer(typeof(T)).Serialize(writer, value);
            return writer.ToString();
        }
    }

    private static PortableSettingsProvider Provider(string machine)
    {
        return ProbeProgram.NewProvider(_active, machine);
    }

    private static object Read(PortableSettingsProvider provider, string name)
    {
        var properties = new SettingsPropertyCollection { ProbeProgram.Settings.Properties[name] };
        return provider.GetPropertyValues(Context, properties)[name].PropertyValue;
    }

    private static SettingsPropertyValue Value(string name, object value)
    {
        return new SettingsPropertyValue(ProbeProgram.Settings.Properties[name]) { PropertyValue = value };
    }

    private static void Save(PortableSettingsProvider provider, string name, object value)
    {
        provider.SetPropertyValues(Context, new SettingsPropertyValueCollection { Value(name, value) });
    }

    private static void MustFail(Action action)
    {
        try { action(); }
        catch (Exception ex) when ((bool)Call(null, "IsSettingsError", ex)) { return; }
        throw new Exception("Expected operation to fail.");
    }

    private static object Call(PortableSettingsProvider provider, string name, params object[] args)
    {
        var scope = provider == null ? BindingFlags.Static : BindingFlags.Instance;
        return typeof(PortableSettingsProvider).GetMethod(name, scope | BindingFlags.NonPublic)
            .Invoke(provider, BindingFlags.DoNotWrapExceptions, null, args, null);
    }

    private static object State(PortableSettingsProvider provider, string name) =>
        typeof(PortableSettingsProvider).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(provider);

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }
}
