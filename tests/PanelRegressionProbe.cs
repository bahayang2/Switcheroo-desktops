using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedWinapi.Windows;
using Switcheroo;
using Switcheroo.Core;

internal static class PanelRegressionProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int flags);

    private static void ShellIconLifetime()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var finder = new WindowIconFinder();
        var extract = typeof(WindowIconFinder).GetMethod("ExtractIconFromPath", Hidden);
        var convert = new IconToBitmapImageConverter();
        void LoadPair(bool checkPixels = false)
        {
            foreach (var size in new[] { WindowIconSize.Small, WindowIconSize.Large })
            {
                BitmapSource image;
                using (var icon = (System.Drawing.Icon)extract.Invoke(finder, [Environment.ProcessPath, size]))
                {
                    image = convert.Convert(icon);
                    if (image == null || !image.IsFrozen || image.PixelWidth != icon.Width || image.PixelHeight != icon.Height)
                        throw new InvalidOperationException($"Invalid {size} shell icon.");
                }
                if (!checkPixels) continue;
                var pixels = new int[image.PixelWidth * image.PixelHeight];
                new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Pbgra32, null, 0)
                    .CopyPixels(pixels, image.PixelWidth * 4, 0);
                if (!pixels.Any(p => p != 0))
                    throw new InvalidOperationException($"Empty {size} image after releasing the shell icon.");
            }
        }
        int Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            int count = GetGuiResources(process.Handle, 1); // GR_USEROBJECTS
            return count > 0 ? count : throw new InvalidOperationException("Unable to measure USER objects.");
        }
        LoadPair(checkPixels: true);
        int before = Count();
        for (int i = 0; i < 64; i++) LoadPair();
        int after = Count();
        Console.WriteLine($"Shell icons=128 USER before={before} after={after}");
        if (after > before + 4) throw new InvalidOperationException("Shell icon handles accumulated.");
    }

    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            var search = (TextBox)panel.FindName("tb");
            var settings = ProbeProgram.Settings;
            var token = "Refill" + Guid.NewGuid().ToString("N");
            var windows = Enumerable.Range(0, 9).Select(i =>
            {
                var window = new Window { Title = token + i, Width = 240, Height = 100, ShowActivated = false };
                window.Show();
                return window;
            }).ToArray();
            var fixtures = windows.Select(window => new WindowInteropHelper(window).Handle).ToArray();
            ProbeProgram.ShowPanel(panel, activate: false);
            var failures = 0;
            Check("formatting reads a title once per pass and picks up renames", TitleReads);
            Check("title suffixes require a strict majority and preserve distinct names", TitleSuffixes);
            Check("row notifications preserve property names and order", RowNotifications);
            Check("Alt+Tab respects tool, no-activate and explicit app flags", WindowFlags);
            Check("blank input preserves the unfiltered list even with a result limit", BlankSearch);
            Check("repeat Tab keeps the original process for dot-search", RepeatTab);
            Check("a reused handle owned by a different PID receives no close request", ChangedOwner);
            Check("highlight actions reject a replacement owner but accept the current window", HighlightOwner);
            Check("process name, icon and executable caches ignore a former window owner", IconOwner);
            Check("both shell icon sizes release their handles", ShellIconLifetime);
            Check("reloading retires icons and paths only for departed windows", RetireWindowCaches);
            Check("a reloaded search removes the closed window by identity", Reload);
            Check("a later selection survives completion of an earlier close", Reselect);
            Check("column wheel input cannot advance the window selection", MixedWheel);
            Check("limited search selects the next match after closing the first", Refill);
            Check("dismissing a batch leaves its second window open", CancelBatch);
            Check("reopening the panel does not resume a dismissed batch", ReopenBatch);
            Check("refusal restores the row and respects both failure policies", Refusal);
            Check("column wheel skips empty desktops in both directions", Wheel);
            Check("changing desktops while closing keeps the new active window", ChangeDesktop);
            Check("two app frames sharing a host keep separate process names", SharedHost);
            return failures == 0 ? 0 : 2;

            object Field(string name) => typeof(MainWindow).GetField(name, Hidden).GetValue(panel);
            object Invoke(string name, params object[] args) =>
                typeof(MainWindow).GetMethod(name, Hidden).Invoke(panel, args);
            IEnumerable<AppWindowViewModel> Rows() => ((IList)Field("_visibleListBoxes"))
                .Cast<ListBox>().SelectMany(list => list.Items.OfType<AppWindowViewModel>());

            AppWindowViewModel[] SearchFixtures()
            {
                search.Clear();
                search.Text = token;
                return Rows().Where(row => fixtures.Contains(row.HWnd)).ToArray();
            }

            ListBox ListFor(AppWindowViewModel row) =>
                ((IList)Field("_visibleListBoxes")).Cast<ListBox>().Single(list => list.Items.Contains(row));

            void TitleReads()
            {
                var row = new AppWindowViewModel(new AppWindow(fixtures[0]));
                var source = HwndSource.FromHwnd(row.HWnd);
                var original = windows[0].Title;
                var wasAnonymous = TitleFormatter.Anonymize;
                int reads = 0;
                IntPtr Count(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
                {
                    if (message == 0x000D) reads++; // WM_GETTEXT
                    return IntPtr.Zero;
                }
                source.AddHook(Count);
                try
                {
                    foreach (var title in new[] { "First", "Renamed" })
                    {
                        windows[0].Title = title + " - Editor";
                        reads = 0;
                        TitleFormatter.FormatTitlesForDisplay([row]);
                        if (reads != 1 || row.FormattedTitle != title)
                            throw new InvalidOperationException($"Reads={reads}, display={row.FormattedTitle}");
                    }
                    var process = row.FormattedProcessTitle;
                    TitleFormatter.Anonymize = true;
                    reads = 0;
                    if (!new WindowFinder().GetWindows().Any(w => w.HWnd == row.HWnd) || reads != 0)
                        throw new InvalidOperationException($"Anonymous enumeration omitted the fixture or read its title {reads} times.");
                    TitleFormatter.FormatTitlesForDisplay([row]);
                    if (reads != 0 || row.FormattedTitle != TitleFormatter.GetFakeTitle(row.HWnd.ToInt32()) ||
                        row.FormattedProcessTitle != process)
                        throw new InvalidOperationException($"Anonymous display read {reads} native titles or changed the process label.");
                    var search = new WindowFilterer();
                    var context = new WindowFilterContext<AppWindowViewModel> { Windows = new[] { row } };
                    const string real = "\"Renamed - Editor\"";
                    var masked = $"\"{row.FormattedTitle}\"";
                    bool visible = search.Filter(context, real).Any();
                    bool suggested = search.Candidates(context, real).Any();
                    if (visible || suggested || reads != 0)
                        throw new InvalidOperationException($"Anonymous real-title match={visible}, candidate={suggested}, reads={reads}.");
                    if (!search.Filter(context, masked).Any() || !search.Candidates(context, masked).Any()
                        || row.WindowTitle != row.FormattedTitle || reads != 0)
                        throw new InvalidOperationException("Anonymous queries must search only the displayed substitute and process.");
                    TitleFormatter.Anonymize = false;
                    TitleFormatter.FormatTitlesForDisplay([row]);
                    if (row.FormattedTitle != "Renamed") throw new InvalidOperationException("Real title was not restored.");
                    if (!search.Filter(context, real).Any() || !search.Candidates(context, real).Any())
                        throw new InvalidOperationException("Real-title matching did not resume.");
                    const string dotted = "Probes.Renamed";
                    reads = 0;
                    var hit = search.FilterPage(context, dotted, 1, out int count).Single();
                    int pageReads = reads;
                    reads = 0;
                    var candidate = search.Candidates(context, dotted).Single();
                    if (pageReads != 1 || reads != 1 || count != 1 || candidate != row ||
                        hit.TitleParts.Single(p => p.IsMatch).Value != "Renamed")
                        throw new InvalidOperationException($"Dotted search: page reads={pageReads}, suggestion reads={reads}.");
                    reads = 0;
                    if (search.Candidates(context, "NoSuchProcessHere.\"Renamed\"").Any() || reads != 0)
                        throw new InvalidOperationException("Process rejection must precede native title reads.");
                }
                finally
                {
                    TitleFormatter.Anonymize = wasAnonymous;
                    source.RemoveHook(Count);
                    windows[0].Title = original;
                }
            }

            void TitleSuffixes()
            {
                var originals = windows.Take(3).Select(w => w.Title).ToArray();
                var rows = fixtures.Take(3).Select(h => new AppWindowViewModel(new AppWindow(h))).ToList();
                try
                {
                    windows[0].Title = "Report - Editor";
                    windows[1].Title = "Summary - Preview";
                    TitleFormatter.FormatTitlesForDisplay(rows.Take(2).ToList());
                    if (rows[0].FormattedTitle != windows[0].Title || rows[1].FormattedTitle != windows[1].Title)
                        throw new InvalidOperationException("A tied suffix was removed.");
                    windows[1].Title = "Summary - Editor";
                    windows[2].Title = "Report";
                    TitleFormatter.FormatTitlesForDisplay(rows);
                    if (rows[0].FormattedTitle != windows[0].Title || rows[1].FormattedTitle != "Summary" ||
                        rows[2].FormattedTitle != "Report")
                        throw new InvalidOperationException("A shared suffix must not turn two windows into Report.");
                    windows[2].Title = "Report  - Editor";
                    TitleFormatter.FormatTitlesForDisplay(rows);
                    if (rows[0].FormattedTitle != "Report" || rows[1].FormattedTitle != "Summary" ||
                        rows[2].FormattedTitle != windows[2].Title)
                        throw new InvalidOperationException("Extra separator space collapsed distinct titles: " +
                            string.Join(", ", rows.Select(row => row.FormattedTitle)));
                }
                finally
                {
                    for (int i = 0; i < originals.Length; i++) windows[i].Title = originals[i];
                }
            }

            void RowNotifications()
            {
                var row = new AppWindowViewModel(new AppWindow(fixtures[0]));
                var names = new List<string>();
                row.PropertyChanged += (_, e) => names.Add(e.PropertyName);
                row.FormattedTitle = "Title";
                typeof(AppWindowViewModel).GetMethod("SetSearchTitle", Hidden).Invoke(row, ["Match"]);
                row.FormattedProcessTitle = "Process";
                row.FormattedProcessTitle = "Process";
                row.IsBeingClosed = true;
                row.ApplyHighlight(null);
                if (!names.SequenceEqual(new[] { "FormattedTitle", "FormattedTitle", "FormattedProcessTitle",
                    "IsBeingClosed", "HighlightBackgroundBrush", "HighlightSolidBrush", "HighlightBorderBrush",
                    "HighlightBorderThickness", "Marker" }))
                    throw new InvalidOperationException(string.Join(", ", names));
            }

            void WindowFlags()
            {
                var window = new AppWindow(fixtures[0]);
                var original = window.ExtendedStyle;
                var plain = original & ~(WindowExStyleFlags.APPWINDOW | WindowExStyleFlags.TOOLWINDOW | WindowExStyleFlags.NOACTIVATE);
                try
                {
                    var title = windows[0].Title;
                    try
                    {
                        windows[0].Title = "";
                        if (window.IsAltTabWindow()) throw new InvalidOperationException("Included an empty title.");
                        windows[0].Title = "窗";
                        if (!window.IsAltTabWindow()) throw new InvalidOperationException("Excluded a one-character title.");
                    }
                    finally { windows[0].Title = title; }
                    foreach (var flag in new[] { WindowExStyleFlags.TOOLWINDOW, WindowExStyleFlags.NOACTIVATE })
                    {
                        window.ExtendedStyle = plain | flag;
                        if (window.IsAltTabWindow()) throw new InvalidOperationException($"Included {flag}");
                        window.ExtendedStyle |= WindowExStyleFlags.APPWINDOW;
                        if (!window.IsAltTabWindow()) throw new InvalidOperationException($"Excluded APPWINDOW + {flag}");
                    }
                }
                finally { window.ExtendedStyle = original; }
            }

            void RetireWindowCaches()
            {
                var loader = new WindowHandleToIconConverter();
                var cache = System.Runtime.Caching.MemoryCache.Default;
                var live = loader.Convert(fixtures[0], null, null, null);
                var livePath = new AppWindow(fixtures[0]).ExecutablePath;
                var batch = Enumerable.Range(0, 32).Select(i => new Window
                {
                    Title = $"Transient icon {i}", Width = 60, Height = 60, Left = -16000,
                    ShowActivated = false, ShowInTaskbar = false
                }).ToArray();
                foreach (var item in batch) item.Show();
                var handles = batch.Select(item => new WindowInteropHelper(item).Handle).ToArray();
                int Paths() => handles.Count(handle => cache.Contains($"ExecutablePath-{handle}-{Environment.ProcessId}"));
                int Cached() => handles.Count(handle =>
                    cache.Contains($"IconImage-{handle}-{Environment.ProcessId}-shortCache") ||
                    cache.Contains($"IconImage-{handle}-{Environment.ProcessId}-longCache"));
                try
                {
                    ProbeProgram.LoadPanel(panel);
                    var listed = ((List<AppWindowViewModel>)Field("_unfilteredWindowList")).Select(row => row.HWnd).ToHashSet();
                    if (!handles.All(listed.Contains)) throw new InvalidOperationException("The icon fixtures were not enumerated.");
                    foreach (var handle in handles) loader.Convert(handle, null, null, null);
                    if (Cached() != handles.Length) throw new InvalidOperationException("Incomplete icon warm-up.");
                    if (Paths() != handles.Length) throw new InvalidOperationException("Incomplete path warm-up.");
                }
                finally { foreach (var item in batch) item.Close(); }
                ProbeProgram.LoadPanel(panel);
                int retained = Cached();
                Console.WriteLine($"Departed window icons retained={retained}/{handles.Length}");
                Console.WriteLine($"Departed window paths retained={Paths()}/{handles.Length}");
                if (Paths() != 0 || livePath == null || !ReferenceEquals(livePath, new AppWindow(fixtures[0]).ExecutablePath))
                    throw new InvalidOperationException("A retired path survived or a live path was evicted.");
                if (retained != 0 || live == null || loader.Convert(fixtures[0], null, null, null) != live)
                    throw new InvalidOperationException("A retired icon survived or a live icon was evicted.");
            }

            void IconOwner()
            {
                var fixture = new Window { Title = "Icon owner", ShowActivated = false };
                var handle = new WindowInteropHelper(fixture).EnsureHandle();
                var window = new AppWindow(handle);
                var load = new WindowHandleToIconConverter();
                var preview = new WindowHandleToCachedIconConverter();
                var cache = System.Runtime.Caching.MemoryCache.Default;
                var stale = new System.Windows.Media.Imaging.BitmapImage();
                string reusedPid = $"ProcessTitle-PID-{Environment.ProcessId}";
                try
                {
                    cache.Set(reusedPid, "FormerProcess", DateTimeOffset.MaxValue);
                    foreach (string suffix in new[] { "", "-" + (Environment.ProcessId + 1) })
                    {
                        cache.Set($"IconImage-{handle}{suffix}-longCache", stale, DateTimeOffset.MaxValue);
                        cache.Set($"IconImage-{handle}{suffix}-shortCache", stale, DateTimeOffset.MaxValue);
                        cache.Set($"ExecutablePath-{handle}{suffix}", "former.exe", DateTimeOffset.MaxValue);
                    }
                    if (preview.Convert(handle, null, null, null) != null ||
                        !string.Equals(window.ExecutablePath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Reused an old owner's placeholder or executable.");
                    if (window.ProcessTitle != System.IO.Path.GetFileNameWithoutExtension(Environment.ProcessPath))
                        throw new InvalidOperationException($"Inherited process name from a reused PID: {window.ProcessTitle}");
                    var loaded = load.Convert(handle, null, null, null);
                    if (loaded == null || loaded == stale || preview.Convert(handle, null, null, null) != loaded ||
                        load.Convert(handle, null, null, null) != loaded)
                        throw new InvalidOperationException("The current owner's icon did not populate both caches.");
                }
                finally
                {
                    cache.Remove(reusedPid);
                    fixture.Close();
                }
                if (preview.Convert(handle, null, null, null) != null || load.Convert(handle, null, null, null) != null ||
                    window.ExecutablePath != null)
                    throw new InvalidOperationException("A closed window still supplied cached identity data.");
            }

            void HighlightOwner()
            {
                var live = SearchFixtures().First();
                var stale = new AppWindowViewModel(live.AppWindow);
                typeof(AppWindowViewModel).GetField("<OriginalProcessId>k__BackingField", Hidden)
                    .SetValue(stale, Environment.ProcessId + 1);
                var before = settings["HighlightRules"];
                var color = new Button { Tag = "Red", DataContext = stale };
                Invoke("ContextMenu_Highlight_Change", color, new RoutedEventArgs());
                if (!Equals(before, settings["HighlightRules"]))
                    throw new InvalidOperationException("A stale swatch changed the replacement process rule.");
                Invoke("ContextMenu_HighlightConfigure", new MenuItem { DataContext = stale }, new RoutedEventArgs());
                if (Field("_highlightConfigWindow") != null || !panel.IsVisible || search.Text != token)
                    throw new InvalidOperationException("A stale configure action left the search.");
                color.DataContext = live;
                Invoke("ContextMenu_Highlight_Change", color, new RoutedEventArgs());
                if (Equals(before, settings["HighlightRules"]))
                    throw new InvalidOperationException("The live window could not be highlighted.");
                Invoke("ContextMenu_Highlight_Change", color, new RoutedEventArgs());
            }

            void ChangedOwner()
            {
                var stale = new AppWindowViewModel(new AppWindow(fixtures[0]));
                // Simulate reuse without redirecting any message to a non-probe window.
                typeof(AppWindowViewModel).GetField("<OriginalProcessId>k__BackingField", Hidden)
                    .SetValue(stale, Environment.ProcessId + 1);
                if ((bool)Invoke("CheckWindowTarget", stale))
                    throw new InvalidOperationException("A row action accepted a different process at the old handle.");
                Close(new[] { stale });
                if (!windows[0].IsVisible || Rows().All(row => row.HWnd != fixtures[0]))
                    throw new InvalidOperationException("The replacement window was closed or removed.");
            }

            void Reload()
            {
                var first = SearchFixtures().First();
                var fixture = windows[Array.IndexOf(fixtures, first.HWnd)];
                var loader = new WindowHandleToIconConverter();
                if (loader.Convert(first.HWnd, null, null, null) == null)
                    throw new InvalidOperationException("Expected an icon before close.");
                int requests = 0;
                AppWindowViewModel replacement = null;
                fixture.Closing += (_, _) =>
                {
                    requests++;
                    search.Clear();
                    replacement = Rows().SingleOrDefault(row => row.HWnd == first.HWnd);
                };
                Close(new[] { first });
                if (System.Runtime.Caching.MemoryCache.Default.Contains($"IconImage-{first.HWnd}-{Environment.ProcessId}-longCache"))
                    throw new InvalidOperationException("Closing a reloaded row left a stale icon.");
                if (System.Runtime.Caching.MemoryCache.Default.Contains($"ExecutablePath-{first.HWnd}-{Environment.ProcessId}"))
                    throw new InvalidOperationException("Closing a reloaded row left a stale executable path.");
                if (requests != 1 || replacement == null || replacement == first ||
                    !first.AppWindow.IsClosedOrHidden || Rows().Any(row => row.HWnd == first.HWnd))
                    throw new InvalidOperationException($"Reload: requests={requests}, visible={fixture.IsVisible}, " +
                        $"panel={panel.IsVisible}, listed={Rows().Count(row => row.HWnd == first.HWnd)}, " +
                        $"cached={((List<AppWindowViewModel>)Field("_unfilteredWindowList")).Count(row => row.HWnd == first.HWnd)}");
                search.Text = token;
                if (Rows().Any(row => row.HWnd == first.HWnd))
                    throw new InvalidOperationException("Searching resurrected a closed window.");
            }

            void Reselect()
            {
                var rows = SearchFixtures();
                var list = ListFor(rows[0]);
                list.SelectedItem = rows[0];
                Close(new[] { rows[0] }, () => list.SelectedItem = rows.Last());
                if ((IntPtr)Invoke("GetSelectedWindowHandle") != rows.Last().HWnd)
                    throw new InvalidOperationException("Close restored an obsolete selection.");
            }

            void MixedWheel()
            {
                var rows = SearchFixtures();
                var list = ListFor(rows[0]);
                list.SelectedItem = rows[0];
                Invoke("NavigateWheel", -240, ModifierKeys.Alt | ModifierKeys.Shift);
                Invoke("NavigateWheel", -120, ModifierKeys.None);
                if (list.SelectedItem != rows[0]) throw new InvalidOperationException("Column input moved a row.");
                Invoke("NavigateWheel", -60, ModifierKeys.None);
                if (list.SelectedItem != rows[1]) throw new InvalidOperationException("Vertical input lost its remainder.");
            }

            void Refusal()
            {
                // Keep the real rows and dispatcher, without desktop deactivation cancelling
                // either timeout. Explicit dismissal is covered separately above.
                ProbeProgram.LoadPanel(panel);
                var batch = SearchFixtures().Take(2).ToArray();
                var refusing = windows[Array.IndexOf(fixtures, batch[0].HWnd)];
                bool refuse = true;
                int attempts = 0;
                refusing.Closing += (_, e) =>
                {
                    if (refuse) { attempts++; e.Cancel = true; }
                };
                try
                {
                    Close(batch, abortOnFailure: true);
                    if (attempts != 1 || batch.Any(row => row.IsBeingClosed || row.AppWindow.IsClosedOrHidden))
                        throw new InvalidOperationException($"Abort: attempts={attempts}, pending={batch[0].IsBeingClosed}, remaining={batch[1].AppWindow.Visible}");
                    Close(batch);
                    if (attempts != 2 || batch[0].IsBeingClosed || !batch[1].AppWindow.IsClosedOrHidden)
                        throw new InvalidOperationException($"Retry: attempts={attempts}, pending={batch[0].IsBeingClosed}, remaining={batch[1].AppWindow.Visible}");
                }
                finally
                {
                    refuse = false;
                    Dismiss();
                }
            }

            void SharedHost()
            {
                var host = new AppWindow(new WindowInteropHelper(panel).Handle);
                var resolve = typeof(AppWindow).GetMethod("ResolveProcessTitle", Hidden)
                    .CreateDelegate<Func<string, string>>(host);
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                var normal = process.ProcessName;
                if (resolve("AppOne") != "AppOne" || resolve("AppTwo") != "AppTwo" ||
                    resolve(string.Empty) != string.Empty || resolve(null) != normal)
                    throw new InvalidOperationException("A frame inherited the name of its host or sibling.");
            }

            void Wheel()
            {
                settings["TwoColumnLayout"] = true;
                var desktops = Enumerable.Range(1, 4).Select(i => new VirtualDesktop(Guid.NewGuid(), $"Desk {i}")).ToArray();
                Invoke("RebuildDesktopColumns", (object)desktops);
                var ids = (Dictionary<IntPtr, Guid?>)Field("_searchDesktopIds");
                ids.Clear();
                ids[fixtures[0]] = desktops[0].Id;
                ids[fixtures[1]] = desktops[2].Id;
                ids[fixtures[2]] = desktops[3].Id;
                Invoke("ConfigureColumnLayout");
                Invoke("SetActiveColumn", 0, Type.Missing, false);
                foreach (var (delta, target) in new[] { (-360, 2), (360, 0), (360, 3), (-360, 0) })
                {
                    Invoke("NavigateWheel", delta, ModifierKeys.Alt | ModifierKeys.Shift);
                    if ((Guid?)Invoke("GetActiveDesktopId") != desktops[target].Id)
                        throw new InvalidOperationException($"Wheel failed to select desktop {target + 1}.");
                }
            }

            void ChangeDesktop()
            {
                ProbeProgram.LoadPanel(panel);
                var rows = SearchFixtures().Take(3).ToArray();
                var desktops = new[] { new VirtualDesktop(Guid.NewGuid(), "Source"), new VirtualDesktop(Guid.NewGuid(), "Destination") };
                Invoke("RebuildDesktopColumns", (object)desktops);
                var ids = (Dictionary<IntPtr, Guid?>)Field("_searchDesktopIds");
                ids.Clear();
                ids[rows[0].HWnd] = ids[rows[1].HWnd] = desktops[0].Id;
                ids[rows[2].HWnd] = desktops[1].Id;
                Invoke("ConfigureColumnLayout");
                Invoke("FilterList", token);
                Invoke("SetActiveColumn", 0, Type.Missing, false);
                ListFor(rows[0]).SelectedItem = rows[0];
                Close(new[] { rows[0] }, () => Invoke("SetActiveColumn", 1, Type.Missing, false));
                if (!rows[0].AppWindow.IsClosedOrHidden || !ListFor(rows[1]).HasItems ||
                    (Guid?)Invoke("GetActiveDesktopId") != desktops[1].Id ||
                    (IntPtr)Invoke("GetSelectedWindowHandle") != rows[2].HWnd)
                    throw new InvalidOperationException("The source column reclaimed focus.");
                Dismiss();
            }

            void BlankSearch()
            {
                var enabled = settings["MaximumResultCountEnabled"];
                var limit = settings["MaximumResultCount"];
                var more = (Button)panel.FindName("ShowRemainingButton");
                var rank = (TextBlock)panel.FindName("SearchRank");
                void CheckBlank(string text)
                {
                    int visible = Rows().Count(row => fixtures.Contains(row.HWnd));
                    if (search.Text != text || visible != fixtures.Length || more.IsVisible || rank.IsVisible)
                        throw new InvalidOperationException($"Blank input: fixtures={visible}/{fixtures.Length}, more={more.IsVisible}, rank={rank.IsVisible}");
                }
                try
                {
                    settings["MaximumResultCountEnabled"] = true;
                    settings["MaximumResultCount"] = 2;
                    search.Text = " ";
                    CheckBlank(" ");
                    search.Text = $" \"{token}\" ";
                    if (Rows().Count() != 2 || !more.IsVisible || !rank.IsVisible)
                        throw new InvalidOperationException("A quoted search lost pagination.");
                    search.Text = " \u3000";
                    CheckBlank(" \u3000");
                    ProbeProgram.LoadPanel(panel);
                    CheckBlank(" \u3000");
                }
                finally
                {
                    settings["MaximumResultCountEnabled"] = enabled;
                    settings["MaximumResultCount"] = limit;
                    search.Clear();
                }
            }

            void RepeatTab()
            {
                typeof(MainWindow).GetField("_foregroundWindow", Hidden).SetValue(panel, new SystemWindow(fixtures[0]));
                settings["AltTabHook"] = true;
                try
                {
                    var args = new AltTabHookEventArgs();
                    Invoke("AltTabPressed", null, args);
                    if (!args.Handled) throw new InvalidOperationException("Tab was not routed to the panel.");
                }
                finally { settings["AltTabHook"] = false; }
                search.Text = "." + token;
                if (!Rows().Select(row => row.HWnd).ToHashSet().SetEquals(fixtures))
                    throw new InvalidOperationException("Dot-search lost the source process.");
            }

            void Refill()
            {
                search.Clear();
                settings["MaximumResultCountEnabled"] = true;
                settings["MaximumResultCount"] = 1;
                search.Text = token;
                var first = Rows().Single();
                if (!fixtures.Contains(first.HWnd)) throw new InvalidOperationException("Not a fixture.");
                Close(new[] { first });
                var selected = (IntPtr)Invoke("GetSelectedWindowHandle");
                if (Rows().Count() != 1 || !fixtures.Contains(selected) || selected == first.HWnd ||
                    ((UIElement)panel.FindName("EmptySearchState")).IsVisible)
                    throw new InvalidOperationException("No replacement selected despite remaining matches.");
            }

            void CancelBatch()
            {
                settings["MaximumResultCountEnabled"] = false;
                search.Clear();
                var batch = Rows().Where(row => fixtures.Contains(row.HWnd)).Take(2).ToArray();
                if (batch.Length != 2) throw new InvalidOperationException("Batch needs two probe windows.");
                Close(batch, Dismiss);
                if (panel.IsVisible || !batch[0].AppWindow.IsClosedOrHidden || batch[1].AppWindow.IsClosedOrHidden)
                    throw new InvalidOperationException("Batch did not stop after the first close.");
            }

            void Dismiss() => Invoke("HideWindow", new object[] { null });

            void ReopenBatch()
            {
                ProbeProgram.ShowPanel(panel, activate: false);
                var batch = Rows().Where(row => fixtures.Contains(row.HWnd)).Take(2).ToArray();
                if (batch.Length != 2) throw new InvalidOperationException("Reopen needs two probe windows.");
                Close(batch, () =>
                {
                    Dismiss();
                    ProbeProgram.ShowPanel(panel, activate: false);
                });
                if (!panel.IsVisible || !batch[0].AppWindow.IsClosedOrHidden || batch[1].AppWindow.IsClosedOrHidden)
                    throw new InvalidOperationException("Old batch affected the new session.");
                Dismiss();
            }

            void Close(AppWindowViewModel[] batch, Action afterRequest = null, bool abortOnFailure = false)
            {
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var frame = new DispatcherFrame();
                var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                timeout.Tick += (_, _) => frame.Continue = false;
                Exception failure = null;
                bool completed = false;
                panel.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        var operation = (Task)Invoke("CloseWindowsAsync", batch, abortOnFailure);
                        afterRequest?.Invoke();
                        await operation;
                        completed = true;
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { frame.Continue = false; }
                }));
                timeout.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timeout.Stop(); }
                if (failure != null) throw new InvalidOperationException("Batch close failed.", failure);
                if (!completed) throw new TimeoutException("Closing probe windows timed out.");
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }

            void Check(string name, Action run)
            {
                try { run(); Console.WriteLine("PASS: " + name); }
                catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL: {name}: {ex.GetBaseException()}"); }
            }
        }
        finally { app.Shutdown(); }
    }
}
