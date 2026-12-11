using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Switcheroo;

internal static class AppearancePreviewProbe
{
    internal static int Run()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = ProbeProgram.Settings;
        try
        {
            settings["Theme"] = "Light";
            settings["UiLanguage"] = "en";
            settings.Save();
            Theme.Apply();

            var panel = new MainWindow { ShowActivated = false };
            app.MainWindow = panel;
            ProbeProgram.ShowPanel(panel, activate: false);
            Drain(panel);

            var version = Named<Run>(panel, "HeaderVersion");
            var expectedVersion = "v" + typeof(MainWindow).Assembly.GetName().Version;
            Require(version.Text.Trim() == expectedVersion, $"header displays assembly version {expectedVersion}");

            var theme = Named<Button>(panel, "QuickTheme");
            var surface = Named<Border>(panel, "Border");
            var initialLight = Background(surface);
            Click(theme);
            Drain(panel);
            var dark = Background(surface);
            Require(dark.R + dark.G + dark.B < initialLight.R + initialLight.G + initialLight.B,
                "the first QuickTheme click darkens the visible panel");
            VerifySaved("Theme", "Dark");
            Click(theme);
            Drain(panel);
            Require(Background(surface) == initialLight, "the second QuickTheme click restores the light panel");
            VerifySaved("Theme", "Light");
            Console.WriteLine("PASS: header version matches the application assembly; QuickTheme applies and saves Dark and Light");

            var help = Named<Button>(panel, "ShowHelpTextBlock");
            var originalMainText = Text(help);
            string originalOptionsText = null;
            string previewOptionsText = null;
            string previewMainText = null;
            Require(!string.IsNullOrWhiteSpace(originalMainText) && !HasCjk(originalMainText),
                "the Main help control starts in English");
            foreach (bool cancel in new[] { true, false })
            {
                var options = new OptionsWindow { ShowActivated = false };
                var language = Named<ComboBox>(options, "LanguageComboBox");
                options.Show();
                Named<TabItem>(options, "AppearanceTab").IsSelected = true;
                Drain(options);
                Require(language.IsVisible && language.IsEnabled, "the language picker is available on Appearance");
                Require(language.Items.OfType<ComboBoxItem>().Select(item => item.Tag).SequenceEqual(new object[] { "en", "zh-TW" }),
                    "the language picker exposes en and zh-TW item tags");
                Require(Equals(language.SelectedValue, "en"), "Options opens with English selected");
                originalOptionsText ??= options.Title;
                Require(options.Title == originalOptionsText && !string.IsNullOrWhiteSpace(originalOptionsText) && !HasCjk(originalOptionsText),
                    "the Options title starts in English");

                language.SelectedValue = "zh-TW";
                Drain(options);
                Require(Equals(language.SelectedValue, "zh-TW"), "the picker selects Traditional Chinese by tag");
                Require(options.IsVisible && panel.IsVisible && options.Title != originalOptionsText && HasCjk(options.Title) &&
                    Text(help) != originalMainText && HasCjk(Text(help)),
                    "the same open Options and Main windows both preview Traditional Chinese");
                Require(Equals(settings["UiLanguage"], "en"), "preview does not change the saved preference in memory");
                previewOptionsText = options.Title;
                previewMainText = Text(help);
                Require(version.Text.Trim() == expectedVersion, "preview does not change the header version");

                // Options warns if OK would save both activation methods disabled.
                if (!cancel)
                    Named<CheckBox>(options, "AltTabCheckBox").IsChecked = true;
                Click(Named<Button>(options, cancel ? "Cancel" : "Ok"));
                Drain(panel);
                Require(!options.IsVisible, $"{(cancel ? "Cancel" : "OK")} closes Options");
                Require(Text(help) == (cancel ? originalMainText : previewMainText),
                    cancel ? "Cancel restores the English Main label" : "OK retains the previewed Main label");
                VerifySaved("UiLanguage", cancel ? "en" : "zh-TW");
            }

            var reopened = new OptionsWindow { ShowActivated = false };
            reopened.Show();
            Drain(reopened);
            Require(Equals(Named<ComboBox>(reopened, "LanguageComboBox").SelectedValue, "zh-TW") &&
                reopened.Title == previewOptionsText, "reopened Options uses the persisted Traditional Chinese preference");
            Console.WriteLine("PASS: en/zh-TW selection previews in the open windows, Cancel reverts, and OK persists across reload");
            return 0;

            void VerifySaved(string setting, string expected)
            {
                settings.Reload();
                Require(Equals(settings[setting], expected), $"portable reload restores {setting}={expected}");
            }
        }
        finally
        {
            app.Shutdown();
        }
    }

    private static T Named<T>(FrameworkElement root, string name) where T : DependencyObject =>
        root.FindName(name) as T ?? throw new InvalidOperationException($"FAIL: missing {typeof(T).Name} {name}");

    private static void Click(Button button) =>
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(button, null);

    private static string Text(Button button) => button.Content as string ?? string.Empty;

    private static bool HasCjk(string text) => text.Any(c => c is >= '\u4E00' and <= '\u9FFF');

    private static Color Background(Border surface) => ((SolidColorBrush)surface.Background).Color;

    private static void Drain(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + detail);
    }
}
