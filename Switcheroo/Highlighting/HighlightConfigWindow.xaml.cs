using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Switcheroo.Core;
using Switcheroo.Core.Highlighting;

namespace Switcheroo.Highlighting
{
    public partial class HighlightConfigWindow : Window
    {
        private const string ImmediateActionsHint = "Removing or reordering rules takes effect immediately.";
        private readonly HighlightService _service;
        private HighlightRule _currentRule;
        private bool _creatingRule;
        private ConfiguredColor _loadedColorChoice;
        private string _ruleStatus = ImmediateActionsHint;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public HighlightConfigWindow(HighlightService service)
        {
            InitializeComponent();
            if (MonitorHelper.GetMonitorFromCursor() is { } monitor)
            {
                MaxHeight = monitor.WpfWorkAreaHeight;
                MaxWidth = monitor.WpfWorkAreaWidth;
            }
            _service = service;

            RefreshList();
            UpdateLanguage(null, EventArgs.Empty);

            Theme.Changed += Theme_Changed;
            UiStrings.Changed += UpdateLanguage;
            Closed += (s, e) =>
            {
                Theme.Changed -= Theme_Changed;
                UiStrings.Changed -= UpdateLanguage;
            };
        }

        private void UpdateLanguage(object sender, EventArgs e)
        {
            RefreshRuleText();
            EmojiPanel.ItemsSource = HighlightPalette.Markers.Select(preset =>
                preset with { Name = UiStrings.Get(preset.Name) }).ToArray();

            var selected = (CmbColor.SelectedItem as ConfiguredColor)?.Hex;
            LoadRuleColor(_currentRule?.ColorHex);
            if (selected != null)
                CmbColor.SelectedValue = selected;
        }

        private void RefreshRuleText()
        {
            RuleStatus.Text = UiStrings.Get(_ruleStatus);
            LegacyRuleHint.Text = _currentRule == null || _currentRule.MatchType == MatchType.ProcessName ? string.Empty : string.Format(
                UiStrings.Get("Inactive legacy rule ({0}): {1}\nEnter a process name to reassign it."),
                UiStrings.Get(_currentRule.MatchType.ToString()), _currentRule.Argument);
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
            var ruleToRestore = _currentRule;

            RulesList.ItemsSource = null;
            RulesList.ItemsSource = _service.Rules;
            SelectRule(ruleToRestore);
            UpdateRuleActions();
        }

        public void SelectRule(HighlightRule rule)
        {
            if (rule != null && _service.Rules.Contains(rule))
            {
                RulesList.SelectedItem = rule;
                RulesList.ScrollIntoView(rule);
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
                ColorHex = HighlightPalette.Colors[0].Hex
            }, creating: true);
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (!ShowActivated) return;

            if (_currentRule != null && RulesList.SelectedItem == null)
                TxtPattern.Focus();
            else if (RulesList.HasItems)
                RulesList.Focus();
            else
                BtnAdd.Focus();
        }

        private void RuleFields_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!e.WidthChanged) return;
            bool stack = e.NewSize.Width < 400;
            Grid.SetColumnSpan(NameField, stack ? 3 : 1);
            Grid.SetColumnSpan(ColorField, stack ? 3 : 1);
            Grid.SetColumn(ColorField, stack ? 0 : 2);
            Grid.SetRow(ColorField, stack ? 1 : 0);
            ColorField.Margin = new Thickness(0, stack ? 12 : 0, 0, 0);
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !CmbColor.IsDropDownOpen)
            {
                e.Handled = true;
                Close();
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void RulesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source != RulesList) return;
            ShowRule(RulesList.SelectedItem as HighlightRule);
        }

        private void UpdateRuleActions()
        {
            int index = RulesList.SelectedIndex;
            BtnRemove.IsEnabled = index >= 0;
            BtnUp.IsEnabled = index > 0;
            BtnDown.IsEnabled = index >= 0 && index < _service.Rules.Count - 1;
        }

        private void ShowRule(HighlightRule rule, bool creating = false)
        {
            _currentRule = rule;
            _creatingRule = creating;
            EditorPanel.IsEnabled = rule != null;
            EditorPanel.Visibility = rule != null ? Visibility.Visible : Visibility.Collapsed;
            EmptyEditor.Visibility = rule == null ? Visibility.Visible : Visibility.Collapsed;
            _ruleStatus = ImmediateActionsHint;
            UpdateRuleActions();
            var legacy = rule != null && rule.MatchType != MatchType.ProcessName;
            LegacyRuleNotice.Visibility = legacy ? Visibility.Visible : Visibility.Collapsed;
            RefreshRuleText();

            if (_currentRule != null)
            {
                TxtName.Text = _currentRule.Name ?? string.Empty;
                TxtPattern.Text = legacy ? string.Empty : _currentRule.Argument ?? string.Empty;
                TxtMarker.Text = _currentRule.Marker ?? string.Empty;

                LoadRuleColor(_currentRule.ColorHex);
                EditorPanel.ScrollToTop();
            }
        }

        private void LoadRuleColor(string colorHex)
        {
            var palette = HighlightPalette.Colors.Select(color =>
                new ConfiguredColor(UiStrings.Get(color.Name), color.Color)).ToArray();
            CmbColor.ItemsSource = palette;
            _loadedColorChoice = palette[0]; // None

            if (!string.IsNullOrWhiteSpace(colorHex) &&
                new ConfiguredColor(string.Empty, colorHex).Color is { A: > 0 } color)
            {
                _loadedColorChoice = palette.FirstOrDefault(item => item.Color == color);
                if (_loadedColorChoice == null)
                {
                    _loadedColorChoice = new ConfiguredColor(string.Format(UiStrings.Get("Custom ({0})"), color), color);
                    CmbColor.ItemsSource = palette.Append(_loadedColorChoice).ToArray();
                }
            }

            CmbColor.SelectedItem = _loadedColorChoice;
        }

        private void AnnounceRuleChange(string message)
        {
            _ruleStatus = message;
            RefreshRuleText();
            UIElementAutomationPeer.CreatePeerForElement(RuleStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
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
                    SelectRule(_service.Rules[Math.Min(selectedIndex, _service.Rules.Count - 1)]);
                    RulesList.Focus();
                }
                else
                    BtnAdd.Focus();
                AnnounceRuleChange("Rule removed.");
            }
        }

        private void BtnUp_Click(object sender, RoutedEventArgs e) => MoveRule(up: true);

        private void BtnDown_Click(object sender, RoutedEventArgs e) => MoveRule(up: false);

        private void MoveRule(bool up)
        {
            if (RulesList.SelectedItem is not HighlightRule rule) return;

            int oldIndex = RulesList.SelectedIndex;
            var action = up ? BtnUp : BtnDown;
            bool hadFocus = action.IsKeyboardFocused;
            if (up) _service.MoveRuleUp(rule);
            else _service.MoveRuleDown(rule);

            if (_service.Rules.IndexOf(rule) == oldIndex) return;
            RefreshListKeepingDraft();
            if (hadFocus)
            {
                if (action.IsEnabled) action.Focus();
                else RulesList.Focus();
            }
            AnnounceRuleChange(up ? "Rule moved up." : "Rule moved down.");
        }

        private void RefreshListKeepingDraft()
        {
            RulesList.SelectionChanged -= RulesList_SelectionChanged;
            try { RefreshList(); }
            finally { RulesList.SelectionChanged += RulesList_SelectionChanged; }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            if (_currentRule == null) return;
            if (!_creatingRule && !_service.Rules.Contains(_currentRule))
            {
                RefreshListKeepingDraft();
                AnnounceRuleChange("Rule changed or removed. Nothing saved. Select a rule to reload it.");
                return;
            }

            var processName = TxtPattern.Text.Trim();
            if (processName.Length == 0)
            {
                MessageBox.Show(this, UiStrings.Get("Enter the executable's process name (without .exe)."), Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtPattern.Focus();
                return;
            }

            var existing = _service.FindMatch(processName);
            if (existing != null && existing != _currentRule && (_creatingRule || !HighlightMatcher.IsMatch(_currentRule, processName)))
            {
                MessageBox.Show(this, UiStrings.Get("A highlight rule already exists for this process. Select it to make changes."), Title,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TxtPattern.Focus();
                return;
            }

            var edited = new HighlightRule
            {
                Id = _currentRule.Id,
                Name = string.IsNullOrWhiteSpace(TxtName.Text) ? processName : TxtName.Text.Trim(),
                MatchType = MatchType.ProcessName,
                Argument = processName,
                Marker = TxtMarker.Text,
                ColorHex = CmbColor.SelectedItem is ConfiguredColor selectedColor && selectedColor != _loadedColorChoice
                    ? selectedColor.Hex
                    : _currentRule.ColorHex
            };
            bool saved = _creatingRule
                ? _service.AddRule(edited)
                : _service.ReplaceRule(_currentRule, edited);
            if (!saved) return;
            RefreshList();
            SelectRule(edited);
            AnnounceRuleChange("Rule saved.");
        }

        private void ClearMarker_Click(object sender, RoutedEventArgs e) => TxtMarker.Text = string.Empty;

        private void Emoji_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: HighlightPreset preset })
                TxtMarker.Text = preset.Marker;
        }
    }
}
