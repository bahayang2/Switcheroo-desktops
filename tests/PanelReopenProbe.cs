using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Switcheroo;

internal static class PanelReopenProbe
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string SearchTerm = "ZirconQuartzFixtureNeedle";
    private const int Warmups = 6;
    private const int Samples = 32;

    internal static int Run(bool typing = false)
    {
        var settings = ProbeProgram.Settings;
        settings["TwoColumnLayout"] = true;
        settings["GroupAppWindows"] = false;
        settings["MaximumResultCountEnabled"] = false;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        Theme.Apply();

        try
        {
            var panel = new MainWindow { ShowActivated = false, Topmost = false };
            var search = (TextBox)panel.FindName("tb");
            var fixtures = Enumerable.Range(0, 7).Select(index => new Window
            {
                Title = index == 0 ? SearchTerm : $"Switcher work document {index}",
                Width = 260, Height = 130, Left = 20 + index * 15, Top = 20 + index * 10,
                ShowActivated = false
            }).ToArray();
            foreach (var fixture in fixtures)
                fixture.Show();
            var handles = fixtures.Select(fixture => new WindowInteropHelper(fixture).Handle).ToArray();
            var owned = handles.ToHashSet();
            var extra = fixtures[^1];
            extra.Hide();
            Drain();

            var type = typeof(MainWindow);
            var focus = type.GetNestedType("InitialFocus", BindingFlags.NonPublic);
            var load = type.GetMethod("LoadData", Hidden, null, new[] { focus }, null);
            var next = type.GetMethod("NextItem", Hidden);
            var hide = type.GetMethod("HideWindow", Hidden);
            var openedByAltTab = type.GetField("_openedByAltTab", Hidden);
            var altTabAutoSwitch = type.GetField("_altTabAutoSwitch", Hidden);
            var updateSearch = type.GetMethod("UpdateSearchPresentation", Hidden);
            var loadArguments = new[] { Enum.Parse(focus, "NextItem") };
            var hideArguments = new object[] { null };
            var listBoxes = (IEnumerable)type.GetField("_listBoxes", Hidden).GetValue(panel);
            var handleProperty = ProbeProgram.AppAssembly.GetType("Switcheroo.AppWindowViewModel", true).GetProperty("HWnd");
            IntPtr RowHandle(object row) => (IntPtr)handleProperty.GetValue(row);

            // Establish a known relative Z-order using only owned windows, without activation.
            // WindowFinder still enumerates and loads the live desktop, including ambient windows.
            foreach (var handle in handles.Take(6).Reverse())
                Raise(handle);

            if (typing)
            {
                var ranked = (List<AppWindowViewModel>)type.GetField("_rankedMatches", Hidden).GetValue(panel);
                foreach (int length in new[] { 0, 360 })
                {
                    var padding = new string('w', length);
                    for (int i = 0; i < 6; i++)
                    {
                        string pair = i % 2 == 0 ? "amber o-pal" : "a-mber opal";
                        fixtures[i].Title = $"{padding} {SearchTerm} {pair} batch{i} {padding}";
                    }
                    load.Invoke(panel, loadArguments);
                    panel.Show();
                    panel.Opacity = 1;
                    search.IsEnabled = true;
                    panel.UpdateLayout();
                    Drain();
                    MeasureInput("stable", SearchTerm[..^1], SearchTerm);
                    MeasureInput("subset", SearchTerm, SearchTerm + " batch1");
                    MeasureInput("reorder", SearchTerm + " amber", SearchTerm + " opal");
                    hide.Invoke(panel, hideArguments);
                    Drain();

                    void MeasureInput(string scenario, string a, string b)
                    {
                        var samples = new List<double>(Samples);
                        var bytes = new List<double>(Samples);
                        for (int i = -Warmups; i < Samples; i++)
                        {
                            var query = (i & 1) == 0 ? a : b;
                            long before = GC.GetAllocatedBytesForCurrentThread();
                            long start = Stopwatch.GetTimestamp();
                            search.Text = query;
                            panel.UpdateLayout();
                            Drain();
                            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                            Require(ranked.Count == (scenario == "subset" && query == b ? 1 : 6)
                                && ranked.All(row => owned.Contains(row.HWnd)), $"Unexpected results for {scenario}.");
                            if (scenario == "reorder")
                                Require(Array.IndexOf(handles, ranked[0].HWnd) % 2 == (i & 1), "Top match did not change.");
                            if (i < 0) continue;
                            samples.Add(elapsed);
                            bytes.Add(allocated);
                        }
                        Console.WriteLine(FormattableString.Invariant(
                            $"PANEL_INPUT scenario={scenario} padding={length} n={Samples} median_ms={Median(samples):F3} median_bytes={Median(bytes)}"));
                    }
                }
                return 0;
            }

            var retired = new List<WeakReference>();
            Measure("unchanged", _ => { }, _ => handles.Take(6));
            Measure("reordered", i => Raise(handles[(i & 1) == 0 ? 1 : 0]),
                i => (i & 1) == 0 ? new[] { handles[1], handles[0] }.Concat(handles.Skip(2).Take(4)) : handles.Take(6));
            Measure("one-row", i =>
            {
                fixtures[2].Title = $"Revised document {i}";
                if ((i & 1) == 0)
                {
                    extra.Show();
                    Raise(handles[^1]);
                }
                else
                    extra.Hide();
            }, i => (i & 1) == 0 ? new[] { handles[^1] }.Concat(handles.Take(6)) : handles.Take(6));
            Measure("search", _ => { }, _ => handles.Take(6), searchOnly: true);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Drain();
            GC.Collect();
            int alive = retired.Count(reference => reference.IsAlive);
            Console.WriteLine($"PANEL_RETENTION retired_models_alive={alive}/{retired.Count}");
            Require(retired.Count > 0 && alive == 0, "Earlier panel snapshots are still reachable.");
            return 0;

            void Measure(string scenario, Action<int> prepare, Func<int, IEnumerable<IntPtr>> expected, bool searchOnly = false)
            {
                object previousSource = null;
                var previous = new Dictionary<IntPtr, (object Item, DependencyObject Container)>();
                int compared = 0, retainedItems = 0, retainedContainers = 0, comparableContainers = 0, retainedSources = 0;
                int minRows = int.MaxValue, maxRows = 0;
                var opens = new List<double>();
                var loads = new List<double>();
                var actions = new List<double>();
                var timer = new Stopwatch();

                for (int i = 0; i < Warmups + Samples; i++)
                {
                    prepare(i);
                    Drain();
                    timer.Restart();
                    load.Invoke(panel, loadArguments);
                    double loadMs = timer.Elapsed.TotalMilliseconds;
                    openedByAltTab.SetValue(panel, true);
                    panel.Show();
                    altTabAutoSwitch.SetValue(panel, true);
                    search.IsEnabled = false;
                    updateSearch?.Invoke(panel, null);
                    panel.Opacity = 1;
                    panel.UpdateLayout();
                    Drain();
                    double openMs = timer.Elapsed.TotalMilliseconds;

                    var lists = listBoxes.Cast<ListBox>().ToArray();
                    var list = lists.Single(box => box.Items.Cast<object>().Any(row => RowHandle(row) == handles[0]));
                    var actual = list.Items.Cast<object>().Select(RowHandle).Where(owned.Contains);
                    Require(actual.SequenceEqual(expected(i)), "Owned rows do not match the fixture snapshot.");
                    int rows = lists.Sum(box => box.Items.Count);
                    var currentSource = list.ItemsSource;
                    var current = new Dictionary<IntPtr, (object Item, DependencyObject Container)>();
                    for (int row = 0; row < list.Items.Count; row++)
                    {
                        var item = list.Items[row];
                        var handle = RowHandle(item);
                        if (owned.Contains(handle))
                        {
                            var tile = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(row);
                            Require(tile.Content == item && tile.DataContext == item &&
                                tile.IsSelected == list.SelectedItems.Contains(item),
                                "A tile retained another window's content or selection.");
                            var title = AppShortcutProbe.Visuals<SmartTitle>(tile).Single();
                            Require(title.Markup == ((AppWindowViewModel)item).FormattedTitle,
                                "A tile displayed another window's title.");
                            current.Add(handle, (item, tile));
                        }
                    }
                    if (scenario == "one-row")
                        Require(((AppWindowViewModel)current[handles[2]].Item).FormattedTitle == fixtures[2].Title,
                            "A surviving window retained its old title.");
                    if (i == 0)
                    {
                        Point Tile(int index) => ((ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(index))
                            .TranslatePoint(new Point(), list);
                        var first = Tile(0);
                        var second = Tile(1);
                        var third = Tile(2);
                        Require(Math.Abs(first.Y - second.Y) < 1 && second.X > first.X &&
                                Math.Abs(first.X - third.X) < 1 && third.Y > first.Y, "Expected rendered two-column rows.");
                    }

                    if (searchOnly)
                    {
                        search.IsEnabled = true;
                        Drain();
                        timer.Restart();
                        search.Text = SearchTerm;
                    }
                    else
                    {
                        var active = ((IEnumerable)type.GetField("_visibleListBoxes", Hidden).GetValue(panel))
                            .Cast<ListBox>().ElementAt((int)type.GetField("_activeColumnIndex", Hidden).GetValue(panel));
                        int selected = active.SelectedIndex;
                        timer.Restart();
                        next.Invoke(panel, null);
                        Require(selected >= 0 && active.Items.Count >= 2 &&
                                active.SelectedIndex == (selected + 1) % active.Items.Count, "Navigation did not advance one row.");
                    }
                    panel.UpdateLayout();
                    Drain();
                    double actionMs = timer.Elapsed.TotalMilliseconds;
                    if (searchOnly)
                    {
                        fixtures[3].Title = $"Restored document {i}";
                        if (i > 0)
                            Require(((AppWindowViewModel)current[handles[3]].Item).FormattedTitle == $"Restored document {i - 1}",
                                "A window excluded by search reopened with a stale title.");
                        Require(list.Items.Cast<object>().Select(RowHandle).Where(owned.Contains).SequenceEqual(new[] { handles[0] }),
                            "Search did not isolate the matching fixture.");
                        foreach (var handle in handles.Skip(1).Take(5))
                        {
                            var removed = (ListBoxItem)current[handle].Container;
                            Require(removed.Content is not AppWindowViewModel && removed.DataContext is not AppWindowViewModel,
                                "A detached row still holds the previous window.");
                        }
                    }

                    if (i >= Warmups)
                    {
                        minRows = Math.Min(minRows, rows);
                        maxRows = Math.Max(maxRows, rows);
                        loads.Add(loadMs);
                        opens.Add(openMs);
                        actions.Add(actionMs);
                        if (ReferenceEquals(previousSource, currentSource))
                            retainedSources++;
                        foreach (var (handle, row) in current)
                        {
                            if (!previous.TryGetValue(handle, out var old))
                                continue;
                            compared++;
                            if (ReferenceEquals(old.Item, row.Item))
                                retainedItems++;
                            if (old.Container != null && row.Container != null)
                            {
                                comparableContainers++;
                                if (ReferenceEquals(old.Container, row.Container))
                                    retainedContainers++;
                            }
                        }
                    }
                    previousSource = currentSource;
                    // Skip the newest snapshots: the hidden panel still owns its current rows.
                    if (i < Warmups)
                        foreach (var row in current.Values)
                            retired.Add(new WeakReference(row.Item));
                    previous = current;
                    hide.Invoke(panel, hideArguments);
                    Drain();
                    // Leave the next timed LoadData to reset the textbox under its own handler guard.
                }

                Console.WriteLine(FormattableString.Invariant(
                    $"PANEL_REOPEN scenario={scenario} n={Samples} rows={minRows}-{maxRows} median_load_ms={Median(loads):F3} median_open_ms={Median(opens):F3} median_{(searchOnly ? "search" : "next")}_ms={Median(actions):F3} sources_retained={retainedSources}/{Samples} items_retained={retainedItems}/{compared} containers_retained={retainedContainers}/{comparableContainers}"));
            }
        }
        catch (InvalidOperationException error) when (error.Data.Contains(nameof(PanelReopenProbe)))
        {
            Console.Error.WriteLine(error.Message);
            return 2;
        }
        catch (Exception error)
        {
            // Production exception text may contain live window data.
            Console.Error.WriteLine("Probe failed: " + (error.InnerException ?? error).GetType().Name);
            return 1;
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static void Drain() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static double Median(List<double> values)
    {
        values.Sort();
        return (values[(values.Count - 1) / 2] + values[values.Count / 2]) / 2;
    }

    private static void Require(bool condition, string message)
    {
        if (condition)
            return;
        var error = new InvalidOperationException(message);
        error.Data[nameof(PanelReopenProbe)] = true;
        throw error;
    }

    private static void Raise(IntPtr handle)
    {
        const uint noMove = 2, noSize = 1, noActivate = 16;
        Require(SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, noMove | noSize | noActivate),
            "Could not change fixture Z-order without activating it.");
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
