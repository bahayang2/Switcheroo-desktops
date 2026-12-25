using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Switcheroo
{
    // Decorate the existing styled TextBlock so WPF measures the actual font,
    // fallback glyphs, DPI and bold spans in the space left by the row's badges.
    public sealed class SmartTitle : Decorator
    {
        public static readonly DependencyProperty MarkupProperty = DependencyProperty.Register(
            nameof(Markup), typeof(string), typeof(SmartTitle),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure,
                (d, e) => ((SmartTitle)d).ResetTitle()));

        public string Markup
        {
            get => (string)GetValue(MarkupProperty);
            set => SetValue(MarkupProperty, value);
        }

        private readonly TextBlock _tip = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
        private readonly List<(int Start, int End)> _matches = new();
        private string _text;
        private int[] _starts;
        private int _lastVisibleCount;

        public SmartTitle()
        {
            ToolTip = _tip;
            DataContextChanged += (_, _) => _tip.Text = "";
            ToolTipClosing += (_, _) => _tip.Text = "";
            ToolTipOpening += (_, e) =>
            {
                // The formatted title may omit a common suffix. Read the original
                // only on hover and never query the window in anonymous mode.
                _tip.Text = FullTitle;
                e.Handled = string.IsNullOrEmpty(_tip.Text);
            };
        }

        public string FullTitle => TitleFormatter.Anonymize ? null : (DataContext as AppWindowViewModel)?.WindowTitle;

        private void ResetTitle()
        {
            _tip.Text = "";
            _text = null;
            _starts = null;
            _matches.Clear();
        }

        private void ReadTitle()
        {
            _text = Markup ?? "";
            if (_text.Contains("<Bold>"))
            {
                var decoded = new System.Text.StringBuilder(_text.Length);
                foreach (var (text, bold) in FormattedTextAttribute.ParseMarkup(_text))
                {
                    int start = decoded.Length;
                    decoded.Append(text);
                    if (bold && decoded.Length > start) _matches.Add((start, decoded.Length));
                }
                _text = decoded.ToString();
            }
            _text = _text.Replace('\r', ' ').Replace('\n', ' ');
        }

        protected override Size MeasureOverride(Size constraint)
        {
            if (Child is not TextBlock label) return base.MeasureOverride(constraint);
            if (_text == null) ReadTitle();

            bool expand = label.TextWrapping == TextWrapping.Wrap;
            Size Measure()
            {
                label.Measure(new Size(expand ? constraint.Width : double.PositiveInfinity, double.PositiveInfinity));
                return label.DesiredSize;
            }

            bool Fits(Size size) => size.Width <= constraint.Width && (!expand || size.Height <= label.LineHeight * 2 + 1);

            void Append(int start, int end)
            {
                foreach (var match in _matches)
                {
                    if (match.Start >= end) break;
                    if (match.End <= start) continue;
                    if (match.Start > start) label.Inlines.Add(new Run(_text[start..match.Start]));
                    int limit = Math.Min(match.End, end);
                    label.Inlines.Add(new Bold(new Run(_text[Math.Max(start, match.Start)..limit])));
                    start = limit;
                }
                if (start < end) label.Inlines.Add(new Run(_text[start..end]));
            }

            if (_matches.Count == 0)
            {
                if (label.Inlines.FirstInline is Bold || label.Inlines.Count > 1) label.Inlines.Clear();
                label.Text = _text;
            }
            else
            {
                label.Inlines.Clear();
                Append(0, _text.Length);
            }
            var full = Measure();
            if (Fits(full)) return full;

            _starts ??= StringInfo.ParseCombiningCharacters(_text);
            int count = _starts.Length;
            int Offset(int i) => i == count ? _text.Length : _starts[i];
            int first = 0, last = 0;
            if (_matches.Count > 0)
            {
                while (Offset(first + 1) <= _matches[0].Start) first++;
                last = first + 1;
                while (Offset(last) < _matches[^1].End) last++;
            }

            var prefix = _matches.Count > 0 ? label.Inlines.FirstInline as Run : null;
            var suffix = _matches.Count > 0 ? label.Inlines.LastInline as Run : null;
            Run leading = null, trailing = null;
            bool allMatchesVisible = true;
            static void SetText(Run run, string text)
            {
                if (run.Text != text) run.Text = text;
            }

            Size Show(int keep)
            {
                if (_matches.Count == 0 || keep == 0)
                {
                    label.Text = _text[..Offset((keep + 1) / 2)] + "…" + _text[Offset(count - keep / 2)..];
                }
                else
                {
                    // Grow from the first match toward the last, then add context.
                    int start = Math.Clamp(first - Math.Max(0, keep - (last - first)) / 2, 0, count - keep);
                    // While all matches fit, only the two surrounding runs change between measurements.
                    if (allMatchesVisible && keep >= last - first)
                    {
                        // Preserve separate ellipsis runs so kerning matches the final clipped layout.
                        if (prefix != null)
                        {
                            SetText(prefix, _text[Offset(start).._matches[0].Start]);
                            if (leading == null) label.Inlines.InsertBefore(prefix, leading = new Run());
                            SetText(leading, start > 0 ? "…" : "");
                        }
                        if (suffix != null)
                        {
                            SetText(suffix, _text[_matches[^1].End..Offset(start + keep)]);
                            if (trailing == null) label.Inlines.Add(trailing = new Run());
                            SetText(trailing, start + keep < count ? "…" : "");
                        }
                        return Measure();
                    }
                    allMatchesVisible = false;
                    label.Inlines.Clear();
                    if (start > 0) label.Inlines.Add(new Run("…"));
                    Append(Offset(start), Offset(start + keep));
                    if (start + keep < count) label.Inlines.Add(new Run("…"));
                }
                return Measure();
            }

            int low = 0, high = count;
            // Adjacent edits often change only the bold span. Recheck both sides of the old cut.
            if (!expand && _lastVisibleCount > 0 && _lastVisibleCount < count)
            {
                int next = _lastVisibleCount + 1;
                if (next < count && Fits(Show(next)))
                    low = next;
                else
                {
                    var previous = Show(_lastVisibleCount);
                    if (Fits(previous)) return previous;
                    high = _lastVisibleCount;
                }
            }
            while (high - low > 1)
            {
                int mid = low + (high - low) / 2;
                if (Fits(Show(mid))) low = mid;
                else high = mid;
            }
            if (!expand) _lastVisibleCount = low;
            var result = Show(low);
            if (Fits(result)) return result;
            label.Text = "";
            return Measure();
        }
    }
}
