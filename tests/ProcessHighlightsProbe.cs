using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Serialization;
using Switcheroo;
using Switcheroo.Core.Highlighting;
using Switcheroo.Highlighting;
using MatchType = Switcheroo.Core.Highlighting.MatchType;

internal static class ProcessHighlightsProbe
{
    private const string CustomColor = "#FF227DBB";
    private const string TranslucentRed = "#80FF0000";

    internal static int Run(string captureDirectory)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var settings = ProbeProgram.Settings;
            HighlightRule[] rules =
            [
                new() { Name = "Old browser class", MatchType = MatchType.WindowClass,
                    Argument = "Chrome_WidgetWin_1", ColorHex = "#FFFF0000", Marker = "🚩" },
                new() { Name = "Old title pattern", MatchType = MatchType.WindowTitleRegex,
                    Argument = ".*", ColorHex = "#FF008000", Marker = "⭐" },
                new() { Name = "Brave", MatchType = MatchType.ProcessName,
                    Argument = "brave", ColorHex = "#FF0000FF", Marker = "🔖" },
                new() { Name = "Orbit", MatchType = MatchType.ProcessName,
                    Argument = "orbit", ColorHex = CustomColor, Marker = "🚩" },
                new() { Name = "Relay", MatchType = MatchType.ProcessName,
                    Argument = "relay", ColorHex = TranslucentRed }
            ];
            using var xml = new StringWriter();
            new XmlSerializer(typeof(System.Collections.Generic.List<HighlightRule>)).Serialize(xml, rules.ToList());
            settings["HighlightRules"] = xml.ToString();
            settings.Save();
            settings.Reload();

            var service = new HighlightService();
            Require(service.FindMatch("CHATGPT") == null && service.FindMatch("Chrome_WidgetWin_1") == null &&
                service.FindMatch("brav") == null && service.FindMatch(" BRAVE ")?.Marker == "🔖",
                "Only exact, case-insensitive process names match; class and title rules are inactive.");
            Require(service.Rules.Count == rules.Length && service.Rules[0].Id == rules[0].Id &&
                service.Rules[1].Argument == ".*", "Legacy rules must load without data loss.");
            Console.WriteLine("PASS: legacy class and title rules are retained without applying");

            Button ButtonNamed(DependencyObject root, string name) => Children<Button>(root)
                .Single(button => AutomationProperties.GetName(button) == name);

            settings["Theme"] = "Light";
            // This probe opens the editor without MainWindow, which normally installs the UI resources.
            ProbeProgram.AppAssembly.GetType("Switcheroo.UiStrings", true)
                .GetMethod("Apply", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                .Invoke(null, new object[] { "en" });
            Theme.Apply();
            var editor = new HighlightConfigWindow(service) { ShowActivated = false };
            editor.SelectRule(service.Rules[0]);
            editor.Show();
            FinishLayout(editor);
            var process = (TextBox)editor.FindName("TxtPattern");
            var hint = (TextBlock)editor.FindName("LegacyRuleHint");
            Require(hint.IsVisible && hint.Text.Contains("Chrome_WidgetWin_1") && process.Text == "",
                "The editor shows the original selector but does not guess a process name.");
            var palette = (ItemsControl)editor.FindName("EmojiPanel");
            var buttons = Children<Button>(palette).ToArray();
            Require(buttons.Length == 20 && buttons.All(b => b.IsVisible && b.ActualWidth >= 24 &&
                !string.IsNullOrWhiteSpace(AutomationProperties.GetName(b))), "All 20 editor presets must render with accessible names.");
            var save = Children<Button>(editor).Single(b => Equals(b.Content, "Save Changes"));
            var bounds = save.TransformToAncestor((FrameworkElement)editor.Content).TransformBounds(new Rect(save.RenderSize));
            var paletteBounds = palette.TransformToAncestor((FrameworkElement)editor.Content)
                .TransformBounds(new Rect(palette.RenderSize));
            Require(save.IsVisible && bounds.Top >= paletteBounds.Bottom && bounds.Bottom <= ((FrameworkElement)editor.Content).ActualHeight,
                "Save Changes must be fully within the editor, below the palette.");
            Capture(editor, "editor-legacy-light");

            process.Text = " chatgpt ";
            Click(ButtonNamed(palette, "Rocket"));
            Click(save);
            Require(!hint.IsVisible && service.FindMatch("ChatGPT") is { Marker: "🚀", ColorHex: "#FFFF0000" },
                "Saving the reassigned rule applies its original color and chosen emoji to ChatGPT.");
            settings.Reload();
            var reloaded = new HighlightService();
            Require(reloaded.FindMatch("CHATGPT") is { Marker: "🚀", Argument: "chatgpt", ColorHex: "#FFFF0000" } chat &&
                chat.Id == rules[0].Id && reloaded.FindMatch("brave")?.Marker == "🔖" &&
                reloaded.Rules[1].MatchType == MatchType.WindowTitleRegex && reloaded.Rules[1].Argument == ".*",
                "Reload preserves the emoji, process scope, and untouched legacy data.");
            settings["Theme"] = "Dark";
            Theme.Apply();
            Capture(editor, "editor-assigned-dark");
            Console.WriteLine("PASS: rendered 20 presets; reassigned a legacy rule and verified emoji and color after reload");

            var colors = (ComboBox)editor.FindName("CmbColor");
            var name = (TextBox)editor.FindName("TxtName");
            editor.SelectRule(service.FindMatch("orbit"));
            Require(colors.SelectedItem is ConfiguredColor custom && custom.Hex == CustomColor &&
                custom.Name.StartsWith("Custom", StringComparison.Ordinal),
                "A valid color outside the palette is shown as Custom, not as None.");
            name.Text = "Orbit review";
            Click(ButtonNamed(palette, "Star"));
            process.Text = "orbit-preview";
            var originalColor = colors.SelectedItem;
            colors.SelectedValue = "#00000000";
            var marker = (TextBox)editor.FindName("TxtMarker");
            var list = (ListBox)editor.FindName("RulesList");
            void CheckPreview(string appName, string expectedColor, string expectedMarker)
            {
                var rule = service.FindMatch(appName);
                list.ScrollIntoView(rule);
                FinishLayout(editor);
                var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(rule);
                var bar = Children<Border>(row).Single(b => b.Name == "RuleColor");
                var badge = Children<Border>(row).Single(b => b.Name == "RuleMarker");
                var color = ((SolidColorBrush)bar.Background).Color;
                Require(expectedColor == null ? color.A == 0 : color.ToString() == expectedColor,
                    $"{appName} preview uses {color} instead of {expectedColor}");
                bool empty = string.IsNullOrEmpty(expectedMarker);
                Require(badge.Visibility == (empty ? Visibility.Collapsed : Visibility.Visible) &&
                    Equals(badge.ToolTip, expectedMarker), $"{appName} marker: {badge.Visibility}, tooltip='{badge.ToolTip}'");
                if (empty) return;
                var title = Children<TextBlock>(row).First(block => block.Text == rule.Name);
                double Left(FrameworkElement element) => element.TranslatePoint(new Point(), row).X;
                Require(Left(title) + title.ActualWidth <= Left(badge) && Left(badge) + badge.ActualWidth <= row.ActualWidth &&
                    Equals(title.ToolTip, rule.Name), "A long name obscures its marker or lacks a tooltip.");
            }
            var orbit = service.FindMatch("orbit");
            CheckPreview("relay", TranslucentRed, null);
            foreach (var (button, index) in new[] { ("BtnUp", 2), ("BtnDown", 3) })
            {
                Click((Button)editor.FindName(button));
                settings.Reload();
                Require(new HighlightService().Rules[index] is { Argument: "orbit", Name: "Orbit", Marker: "🚩", ColorHex: CustomColor },
                    "Reordering should persist only the new position, not the draft.");
                Require(list.SelectedItem == orbit && list.SelectedIndex == index && name.Text == "Orbit review" &&
                    process.Text == "orbit-preview" && marker.Text == "⭐" && Equals(colors.SelectedValue, "#00000000"),
                    $"{button} lost draft: {name.Text}, {process.Text}, {marker.Text}, {colors.SelectedValue}");
            }
            Console.WriteLine("PASS: moving rules persists order without discarding or committing editor changes");
            process.Text = "orbit";
            colors.SelectedItem = originalColor;
            Click(save);
            editor.SelectRule(service.FindMatch("relay"));
            Require(colors.SelectedValue is string color && color == TranslucentRed,
                "A translucent palette hue is not replaced with the opaque palette color.");
            name.Text = "Relay build";
            Click(save);
            settings.Reload();
            reloaded = new HighlightService();
            Require(reloaded.FindMatch("orbit") is { Name: "Orbit review", Marker: "⭐", ColorHex: CustomColor } &&
                reloaded.FindMatch("relay") is { Name: "Relay build", ColorHex: TranslucentRed },
                "Name and marker edits preserve valid custom colors exactly after reload.");
            CheckPreview("orbit", CustomColor, "⭐");
            CheckPreview("relay", TranslucentRed, "");

            editor.SelectRule(service.FindMatch("brave"));
            Require(colors.Items.OfType<ConfiguredColor>().All(item => item.Hex != CustomColor && item.Hex != TranslucentRed),
                "A saved color is offered only for its own rule.");
            editor.SelectRule(service.FindMatch("orbit"));
            colors.SelectedValue = "#00000000";
            Click(save);
            settings.Reload();
            Require(new HighlightService().FindMatch("orbit") is { ColorHex: "#00000000", Marker: "⭐" },
                "Explicitly choosing None removes the custom color without clearing the marker.");
            CheckPreview("orbit", null, "⭐");
            var active = service.FindMatch("orbit");
            name.Text = "In progress";
            var replacement = new HighlightRule
            {
                Id = active.Id, Argument = "orbit", Name = "Orbit review", MatchType = MatchType.ProcessName,
                ColorHex = "#FFFF0000", Marker = "⭐"
            };
            Require(service.ReplaceRule(active, replacement), "The external color change failed.");
            Click(save);
            var status = (TextBlock)editor.FindName("RuleStatus");
            Require(status.Text.Contains("Nothing saved") && list.SelectedIndex == -1, "The editor did not announce the conflict.");
            Capture(editor, "editor-conflict");
            Click(save);
            settings.Reload();
            var afterChange = new HighlightService().Rules.Where(rule => rule.Id == active.Id).ToList();
            Require(afterChange.Count == 1 && afterChange[0].ColorHex == "#FFFF0000" &&
                afterChange[0].Name == "Orbit review" && name.Text == "In progress",
                $"Saving a stale draft duplicated or overwrote the rule: {afterChange.Count} copies.");
            editor.SelectRule(replacement);
            Require(name.Text == replacement.Name && Equals(colors.SelectedValue, replacement.ColorHex),
                "Reselecting did not show the external change.");
            name.Text = "Pending";
            Require(service.RemoveRule(replacement), "The external removal failed.");
            Click(save);
            settings.Reload();
            Require(new HighlightService().FindMatch("orbit") == null && name.Text == "Pending",
                "Saving a stale draft brought back a removed rule or discarded the edit.");
            Click((Button)editor.FindName("BtnAdd"));
            process.Text = "comet";
            Click(save);
            settings.Reload();
            Require(new HighlightService().FindMatch("comet")?.Name == "comet", "A new rule could not be saved.");
            Console.WriteLine("PASS: stale edits do not duplicate, overwrite or restore externally changed rules");
            editor.Width = editor.MinWidth;
            name.Text = "Comet — a long custom name for a workspace";
            marker.Text = "WIP";
            Click(save);
            CheckPreview("comet", null, "WIP");
            foreach (string theme in new[] { "Dark", "Light" })
            {
                settings["Theme"] = theme;
                Theme.Apply();
                foreach (double width in new[] { editor.MinWidth, 816d })
                {
                    editor.Width = width;
                    FinishLayout(editor);
                    var document = Children<RichTextBox>(marker).Single().Document;
                    var run = new System.Windows.Documents.TextRange(document.ContentStart, document.ContentEnd);
                    var ink = run.GetPropertyValue(System.Windows.Documents.TextElement.ForegroundProperty);
                    var label = Children<TextBlock>(colors).Single(t => t.Text == "None");
                    bool stacked = colors.TranslatePoint(new Point(), editor).Y > name.TranslatePoint(new Point(), editor).Y + name.ActualHeight;
                    Capture(editor, $"editor-{theme}-{width}");
                    Require(stacked == (width == editor.MinWidth) && colors.ActualWidth >= 150 &&
                        label.TranslatePoint(new Point(label.ActualWidth, 0), colors).X <= colors.ActualWidth - 18,
                        $"{theme} {width}: color label clipped or misaligned: {colors.ActualWidth}, stacked={stacked}");
                    Require(run.Text.Trim() == "WIP" && ink.ToString() == editor.Foreground.ToString(),
                        $"{theme} {width}: marker {ink}, expected {editor.Foreground}, outer={marker.Foreground}");
                }
            }
            Console.WriteLine("PASS: readable marker and color label at both editor widths in both themes");
            Console.WriteLine("PASS: rule previews retain custom colors, transparency and long-name marker bounds");
            editor.Close();
            Console.WriteLine("PASS: custom colors are shown and survive edits; explicitly choosing None still clears the color");
            return 0;
        }
        finally { app.Shutdown(); }

        void Capture(Window window, string name)
        {
            if (captureDirectory == null)
                return;
            FinishLayout(window);
            SaveImage((FrameworkElement)window.Content, Path.Combine(captureDirectory, name + ".png"));
        }
    }

    internal static void SaveImage(FrameworkElement element, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * 2),
            (int)Math.Ceiling(element.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        image.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void FinishLayout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static System.Collections.Generic.IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
