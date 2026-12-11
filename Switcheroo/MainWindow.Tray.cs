using System.Windows;
using System.Windows.Media;
using Color = System.Drawing.Color;
using Forms = System.Windows.Forms;

namespace Switcheroo
{
    public partial class MainWindow
    {
        private static void UpdateTrayMenuTheme(Forms.ToolStripDropDown menu, Forms.ToolStripDropDown diagnostic)
        {
            if (Forms.SystemInformation.HighContrast)
            {
                menu.RenderMode = diagnostic.RenderMode = Forms.ToolStripRenderMode.System;
                menu.ResetBackColor();
                diagnostic.ResetBackColor();
                return;
            }

            var colors = new TrayMenuColors();
            var renderer = new TrayMenuRenderer(colors);
            // WinForms can paint or print the control background before calling the renderer.
            menu.BackColor = diagnostic.BackColor = colors.ToolStripDropDownBackground;
            menu.Renderer = diagnostic.Renderer = renderer;
        }

        private sealed class TrayMenuRenderer(TrayMenuColors colors) : Forms.ToolStripProfessionalRenderer(colors)
        {
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? colors.Text : colors.MutedText;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item.Enabled ? colors.Text : colors.MutedText;
                base.OnRenderArrow(e);
            }
        }

        private sealed class TrayMenuColors : Forms.ProfessionalColorTable
        {
            private readonly Color _surface = ReadColor("ControlBackgroundBrush", System.Drawing.SystemColors.Menu);
            private readonly Color _gutter = ReadColor("WindowBackgroundBrush", System.Drawing.SystemColors.Menu);
            private readonly Color _border = ReadColor("SubtleBorderBrush", System.Drawing.SystemColors.ControlDark);
            private readonly Color _hover = ReadColor("ControlMouseOverBrush", System.Drawing.SystemColors.MenuHighlight);
            private readonly Color _pressed = ReadColor("ControlPressedBrush", System.Drawing.SystemColors.MenuHighlight);
            private readonly Color _focus = ReadColor("FocusBrush", System.Drawing.SystemColors.Highlight);
            // Keep the system surface behind the native WinForms check glyph.
            private static Color CheckSurface => System.Drawing.SystemColors.Window;

            internal Color Text { get; } = ReadColor("PrimaryTextBrush", System.Drawing.SystemColors.MenuText);
            internal Color MutedText { get; } = ReadColor("SecondaryTextBrush", System.Drawing.SystemColors.GrayText);

            public override Color ToolStripDropDownBackground => _surface;
            public override Color ImageMarginGradientBegin => _gutter;
            public override Color ImageMarginGradientMiddle => _gutter;
            public override Color ImageMarginGradientEnd => _gutter;
            public override Color MenuItemSelected => _hover;
            public override Color MenuItemSelectedGradientBegin => _hover;
            public override Color MenuItemSelectedGradientEnd => _hover;
            public override Color MenuItemPressedGradientBegin => _pressed;
            public override Color MenuItemPressedGradientMiddle => _pressed;
            public override Color MenuItemPressedGradientEnd => _pressed;
            public override Color MenuItemBorder => _focus;
            public override Color MenuBorder => _border;
            public override Color SeparatorDark => _border;
            public override Color SeparatorLight => _surface;
            public override Color CheckBackground => CheckSurface;
            public override Color CheckSelectedBackground => CheckSurface;
            public override Color CheckPressedBackground => CheckSurface;

            private static Color ReadColor(string key, Color fallback)
            {
                return Application.Current?.TryFindResource(key) is SolidColorBrush brush
                    ? Color.FromArgb(brush.Color.A, brush.Color.R, brush.Color.G, brush.Color.B)
                    : fallback;
            }
        }
    }
}
