using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Switcheroo;

internal static class FilterControlsProbe
{
    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            Theme.Apply();
            var panel = new MainWindow();
            app.MainWindow = panel;
            for (int i = 0; i < 2; i++)
                new Window { Title = "Filter fixture " + i, Width = 220, Height = 90, ShowActivated = false }.Show();
            ProbeProgram.ShowPanel(panel);
            var search = (TextBox)panel.FindName("tb");
            var tags = (WrapPanel)panel.FindName("FilterTags");
            var popup = (Popup)panel.FindName("FilterPopup");
            var choices = (ListBox)panel.FindName("FilterChoices");
            var handler = typeof(MainWindow).GetMethod("HandleFilterKey", BindingFlags.NonPublic | BindingFlags.Instance);
            bool KeyHandled(Key key) => (bool)handler.Invoke(panel, new object[] { key, ModifierKeys.None });
            void Type(string text)
            {
                search.Text = text;
                search.CaretIndex = text.Length;
                panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException(message);
            }

            Click((Button)panel.FindName("AddFilterButton"));
            Check(popup.IsOpen && choices.Items.Count >= 3, "Filter picker lacks choices");
            Check(KeyHandled(Key.Enter) && search.Text.Trim() == "is:pinned", "Pinned picker failed");
            Type("fixture app:");
            Check(popup.IsOpen && choices.Items.Cast<object>().Any(item =>
                (int)item.GetType().GetProperty("Count").GetValue(item) >= 2), "Missing grouped app counts");
            Check(KeyHandled(Key.Down) && KeyHandled(Key.Up) && KeyHandled(Key.Enter), "Completion navigation failed");
            Check(search.Text.StartsWith("fixture app:") && tags.Children.Count == 1 && !popup.IsOpen,
                "App completion lost query or tag");
            Check(!KeyHandled(Key.Up), "Closed completion stole navigation");
            Type("fixture desktop:");
            Check(popup.IsOpen && KeyHandled(Key.Enter) && search.Text.Trim() == "fixture desktop:1",
                "Desktop completion failed");
            const string prefix = "fixture desktop:\"cur";
            Type(prefix);
            Check(popup.IsOpen, "Unfinished quoted desktop lost its suggestions");
            Type(prefix + " rent\" is:pinned");
            search.CaretIndex = prefix.Length;
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(!popup.IsOpen, "Completion can replace half of a quoted name at its inner space");
            Type("fixture desktop: is:pinned");
            search.CaretIndex = "fixture desktop:".Length;
            Check(popup.IsOpen && KeyHandled(Key.Enter) && search.Text == "fixture desktop:1 is:pinned",
                "Completing a token before another filter damaged its neighbor");
            Type("fixture app:\"Two Words\" is:pinned desktop:1");
            Check(tags.Children.Count == 3, "Quoted filter tags failed");
            Click((Button)tags.Children[0]);
            Check(search.Text == "fixture is:pinned desktop:1" && tags.Children.Count == 2,
                "Removal damaged adjacent terms");
            Type("app:");
            Check(popup.IsOpen && !KeyHandled(Key.Tab) && !popup.IsOpen, "Tab must pass to rank navigation");
            Type("desktop:");
            Check(KeyHandled(Key.Escape) && !popup.IsOpen && search.Text == "desktop:", "Escape damaged query");
            Console.WriteLine("PASS: filter picker, counts, completion, keyboard routing and quoted tag removal");
            return 0;
        }
        finally { app.Shutdown(); }
    }
}
