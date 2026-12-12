using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Switcheroo;
using Switcheroo.Core;

internal static class SearchUxProbe
{
    internal static int Run(string directory)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            ProbeProgram.Settings["WindowPreviewEnabled"] = false;
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            const string term = "LedgerDemo";
            var fixtures = new[] { term, term + " notes", "Weekly " + term, "Ledger Demo" }
                .Select(title => new Window { Title = title, Width = 240, Height = 100,
                    Content = new TextBlock { Text = title }, ShowActivated = false }).ToArray();
            foreach (var window in fixtures) window.Show();
            ProbeProgram.ShowPanel(panel, activate: false);
            var search = (TextBox)panel.FindName("tb");
            foreach (var theme in new[] { "Light", "Dark" })
            {
                ProbeProgram.Settings["Theme"] = theme;
                Theme.Apply();
                ProbeProgram.AppAssembly.GetType("Switcheroo.UiStrings")
                    .GetMethod("Apply", BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { theme == "Light" ? "en" : "zh-TW" });
                foreach (var query in new[] { term, term + "Unavailable", "app:Switcheroo " + term })
                {
                    search.Text = query;
                    panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    panel.UpdateLayout();
                    string state = query == term ? "match" : query.Contains(':') ? "filter" : "empty";
                    ProcessHighlightsProbe.SaveImage((FrameworkElement)panel.Content,
                        Path.Combine(directory, $"{state}-{theme}.png"));
                }
            }
            Console.WriteLine("PASS: captured panel states");
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            object Field(string name) => typeof(MainWindow).GetField(name, hidden).GetValue(panel);
            object Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, hidden).Invoke(panel, args);
            var handles = fixtures.Select(f => new WindowInteropHelper(f).Handle).ToArray();
            var ranked = (List<AppWindowViewModel>)Field("_rankedMatches");
            IntPtr Selected() => (IntPtr)Call("GetSelectedWindowHandle");
            void Check(bool ok, string text)
            {
                if (!ok) throw new InvalidOperationException(text);
                Console.WriteLine("PASS: " + text);
            }

            var desks = new[] { new VirtualDesktop(Guid.NewGuid(), "Work"), new VirtualDesktop(Guid.NewGuid(), "Home") };
            Call("RebuildDesktopColumns", (object)desks);
            var ids = (Dictionary<IntPtr, Guid?>)Field("_searchDesktopIds");
            for (int i = 0; i < handles.Length; i++)
                ids[handles[i]] = desks[(i + 1) % 2].Id;
            Call("ConfigureColumnLayout");
            Call("SetActiveColumn", 0, Type.Missing, false);
            search.Text = term;
            Check(ranked.Select(row => row.HWnd).SequenceEqual(handles) && Selected() == handles[0],
                "exact, prefix, contains, fuzzy ranking selects the other desktop");
            Call("CycleSearchResult", 1);
            Call("FilterList", term);
            Check(Selected() == handles[1] && ((TextBlock)panel.FindName("SearchRank")).Text == "2 / 4",
                "Tab crosses columns and refresh preserves the manual rank");
            Call("CycleSearchResult", -1);
            Call("CycleSearchResult", -1);
            Check(Selected() == handles[3], "reverse cycling wraps globally");
            var recent = (List<(IntPtr, int)>)Field("_recentForegroundWindows");
            recent.Clear();
            recent.Add((handles[1], Environment.ProcessId));
            search.Text = "Ledger";
            Check(Selected() == handles[1], "the most recently used prefix wins a tie");
            search.Text = term;
            Check(Selected() == handles[0], "editing restores the best match");
            var preference = ranked.Single(row => row.HWnd == handles[2]);
            Call("SetWindowPreference", preference, true, "WorkBudget", 7);
            fixtures[2].Title = "Title changed";
            search.Clear();
            search.Text = "is:pinned WorkBudget";
            Check(ranked.Count == 1 && Selected() == handles[2] && ranked[0].ShortcutLabel == "Alt+7" &&
                ranked[0].FormattedTitle.Contains("Title changed"), "a pin, alias and shortcut survive a title change and reload");
            TitleFormatter.Anonymize = true;
            Call("FilterList", search.Text);
            Check(ranked.Count == 0, "anonymous mode excludes alias searches");
            TitleFormatter.Anonymize = false;
            fixtures[2].Close();
            search.Clear();
            Check(!(bool)Call("HasWindowShortcut", 7) && ((System.Collections.IDictionary)Field("_windowPreferences")).Count == 0,
                "closed windows release temporary preferences");
            return 0;
        }
        finally { app.Shutdown(); }
    }
}
