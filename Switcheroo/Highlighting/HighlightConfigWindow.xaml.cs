using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Switcheroo.Core.Highlighting;

namespace Switcheroo.Highlighting
{
    public partial class HighlightConfigWindow : Window
    {
        private readonly HighlightService _service;
        private HighlightRule _currentRule;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public HighlightConfigWindow(HighlightService service)
        {
            InitializeComponent();
            _service = service;

            CmbColor.ItemsSource = HighlightPalette.Colors;

            RefreshList();
            
            Theme.Changed += Theme_Changed;
            Closed += (s, e) => Theme.Changed -= Theme_Changed;
        }

        private void Theme_Changed(object sender, EventArgs e)
        {
            UpdateWindowChrome();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            UpdateWindowChrome();
        }

        private void UpdateWindowChrome()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                // Check if we are using the dark theme resource
                bool isDark = Theme.IsUsingDarkTheme(); 
                int useImmersiveDarkMode = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useImmersiveDarkMode, sizeof(int));
            }
            catch
            {
                // DWM API might not be available or failed
            }
        }

        private void RefreshList()
        {
            // 1. Capture the rule we want to keep selected BEFORE clearing the list
            var ruleToRestore = _currentRule;

            // 2. Reset the source
            RulesList.ItemsSource = null;
            RulesList.ItemsSource = _service.Rules;

            // 3. Restore the selection using the local variable
            if (ruleToRestore != null && _service.Rules.Contains(ruleToRestore))
            {
                RulesList.SelectedItem = ruleToRestore;
            }
        }

        public void SelectRule(HighlightRule rule)
        {
            if (_service.Rules.Contains(rule))
            {
                RulesList.SelectedItem = rule;
            }
        }

        internal void StartNewRule(string processName)
        {
            RulesList.SelectedItem = null;
            ShowRule(new HighlightRule
            {
                Name = processName,
                Argument = processName,
                MatchType = MatchType.ProcessName,
                ColorHex = Colors.Transparent.ToString()
            });
        }

        private void RulesList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            ShowRule(RulesList.SelectedItem as HighlightRule);

        private void ShowRule(HighlightRule rule)
        {
            _currentRule = rule;
            EditorPanel.IsEnabled = rule != null;
            var legacy = rule != null && rule.MatchType != MatchType.ProcessName;
            LegacyRuleHint.Visibility = legacy ? Visibility.Visible : Visibility.Collapsed;
            LegacyRuleHint.Text = legacy
                ? $"Inactive legacy rule ({rule.MatchType}): {rule.Argument}\nEnter a process name to reassign it."
                : string.Empty;

            if (_currentRule != null)
            {
                TxtName.Text = _currentRule.Name;
                TxtPattern.Text = legacy ? string.Empty : _currentRule.Argument;
                TxtMarker.Text = _currentRule.Marker;

                try
                {
                    Color ruleColor = (Color)ColorConverter.ConvertFromString(_currentRule.ColorHex);

                    if (ruleColor.A == 0)
                        // If fully transparent, select "None"
                        CmbColor.SelectedIndex = 0;
                    else
                    {
                        // Force Alpha to 255 (Opaque) to match the Dropdown items
                        ruleColor.A = 255;
                        CmbColor.SelectedValue = ruleColor.ToString();
                    }
                }
                catch 
                {
                    CmbColor.SelectedIndex = 0;
                }

                // Fallback: If no color matches (e.g. null, empty, or different transparent code), select None
                if (CmbColor.SelectedIndex == -1)
                    CmbColor.SelectedIndex = 0;
            }
        }

        private void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            StartNewRule(string.Empty);
            TxtPattern.Focus();
        }

        private void BtnRemove_Click(object sender, RoutedEventArgs e)
        {
            if (RulesList.SelectedItem is HighlightRule rule)
            {
                int selectedIndex = RulesList.SelectedIndex;
                if (!_service.RemoveRule(rule)) return;
                _currentRule = null;
                RefreshList();

                if (_service.Rules.Count > 0)
                {
                    // Select the item at the same index (next item), or the last item if we removed the last one
                    RulesList.SelectedIndex = Math.Min(selectedIndex, _service.Rules.Count - 1);
                }
            }
        }

        private void BtnUp_Click(object sender, RoutedEventArgs e)
        {
            if (RulesList.SelectedItem is HighlightRule rule)
            {
                _service.MoveRuleUp(rule);
                RefreshList();
                RulesList.SelectedItem = rule;
            }
        }

        private void BtnDown_Click(object sender, RoutedEventArgs e)
        {
            if (RulesList.SelectedItem is HighlightRule rule)
            {
                _service.MoveRuleDown(rule);
                RefreshList();
                RulesList.SelectedItem = rule;
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (_currentRule == null) return;

            var processName = TxtPattern.Text.Trim();
            if (processName.Length == 0)
            {
                MessageBox.Show(this, "Enter the executable's process name (without .exe).", Title);
                TxtPattern.Focus();
                return;
            }

            var existing = _service.FindMatch(processName);
            if (existing != null && existing != _currentRule && !HighlightMatcher.IsMatch(_currentRule, processName))
            {
                MessageBox.Show(this, "A highlight rule already exists for this process. Select it to make changes.", Title);
                return;
            }

            var edited = new HighlightRule
            {
                Id = _currentRule.Id,
                Name = string.IsNullOrWhiteSpace(TxtName.Text) ? processName : TxtName.Text.Trim(),
                MatchType = MatchType.ProcessName,
                Argument = processName,
                Marker = TxtMarker.Text,
                ColorHex = (string)CmbColor.SelectedValue
            };
            bool saved = _service.Rules.Contains(_currentRule)
                ? _service.ReplaceRule(_currentRule, edited)
                : _service.AddRule(edited);
            if (!saved) return;
            RefreshList();
            SelectRule(edited);
        }

        private void Emoji_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: HighlightPreset preset })
                TxtMarker.Text = preset.Marker;
        }
    }
}
