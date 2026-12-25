using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Switcheroo;
using Switcheroo.Core;

internal static class SmartTitleProbe
{
    internal static void Run()
    {
        const string title = "Quarterly report — accounts and reconciliation — draft version 2026.xlsx";
        const string cluster = "e\u0301\U0001F469\u200D\U0001F4BB";
        var anonymous = TitleFormatter.Anonymize;
        var fixture = new Window { Title = title + " - Spreadsheet", ShowActivated = false, ShowInTaskbar = false };
        try
        {
            TitleFormatter.Anonymize = false;
            var row = new AppWindowViewModel(new AppWindow(new WindowInteropHelper(fixture).EnsureHandle()));
            var rows = new StackPanel();
            var card = new Border { Child = rows, Padding = new Thickness(16), Background = Brushes.White };
            SmartTitle Add(string markup)
            {
                var control = new SmartTitle
                {
                    Child = new TextBlock { FontSize = 14, Foreground = Brushes.Black },
                    Markup = markup, DataContext = row, Margin = new Thickness(0, 5, 0, 5)
                };
                rows.Children.Add(control);
                return control;
            }
            var normal = Add(title);
            var search = Add("Archive of prior quarterly reports — <Bold>R&amp;D</Bold> — version history and detailed notes.xlsx");
            var unicode = Add(string.Concat(Enumerable.Repeat(cluster, 40)));
            var accent = Add("Caf<Bold>e\u0301</Bold> — <Bold>👩‍💻</Bold> — report");
            void Layout(double width)
            {
                card.Measure(new Size(width, double.PositiveInfinity));
                card.Arrange(new Rect(0, 0, width, card.DesiredSize.Height));
                card.UpdateLayout();
                foreach (SmartTitle control in rows.Children)
                    Require(control.Child.DesiredSize.Width <= control.ActualWidth + 0.01, "Title exceeds available width.");
            }

            Layout(290);
            string text = ((TextBlock)normal.Child).Text;
            Require(text.StartsWith("Quarter") && text.Contains('…') && text.EndsWith(".xlsx"), "Expected both ends.");
            var matched = (TextBlock)search.Child;
            var visible = new TextRange(matched.ContentStart, matched.ContentEnd).Text;
            Require(visible.StartsWith("…") && visible.EndsWith("…") &&
                matched.Inlines.OfType<Bold>().Any(b => ((Run)b.Inlines.FirstInline).Text == "R&D"),
                $"The decoded search match must remain visible and bold. Label: '{visible}', " +
                $"bold: '{string.Join(",", matched.Inlines.OfType<Bold>().Select(b => ((Run)b.Inlines.FirstInline).Text))}'.");
            var remainder = ((TextBlock)unicode.Child).Text.Replace(cluster, "").Replace("e\u0301", "")
                .Replace("\U0001F469\u200D\U0001F4BB", "");
            Require(remainder == "…", "Trimming split a grapheme cluster.");
            var accentLabel = (TextBlock)accent.Child;
            var rendered = new TextRange(accentLabel.ContentStart, accentLabel.ContentEnd).Text;
            Require(rendered == "Cafe\u0301 — 👩‍💻 — report",
                $"Highlighted graphemes must survive rendering: '{rendered}'");
            Require(normal.FullTitle == fixture.Title, "The tooltip must include the original application suffix.");
            ProcessHighlightsProbe.SaveImage(card,
                @"C:\Users\baha\AppData\Local\SwitcherooDesktopsBuild\tests\captures\after\smart-title.png");

            var reused = Add("");
            var padding = string.Concat(Enumerable.Repeat("評審 " + cluster + " Archive of records — ", 6));
            foreach (int width in new[] { 290, 291, 160, 520, 280 })
            {
                foreach (var hit in new[] { "R", "R&amp;", "R&amp;D", "👩‍💻", "quarterly report", "版本" })
                {
                    reused.Markup = padding + "<Bold>" + hit + "</Bold>" + padding;
                    var fresh = Add(reused.Markup);
                    Layout(width);
                    var label = (TextBlock)reused.Child;
                    Require(label.Text == ((TextBlock)fresh.Child).Text &&
                        label.Inlines.OfType<Bold>().Any() && label.Text.Contains('…'),
                        $"Reusing a title changed its clipping at width {width}, hit {hit}.");
                    rows.Children.Remove(fresh);
                }
            }
            rows.Children.Remove(reused);

            var titleLabel = (TextBlock)normal.Child;
            titleLabel.LineHeight = 17;
            titleLabel.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            titleLabel.TextWrapping = TextWrapping.Wrap;
            Layout(290);
            Require(titleLabel.DesiredSize.Height > 18 && titleLabel.DesiredSize.Height <= 35 &&
                titleLabel.Text.Length > text.Length, "Expanded title must use at most two lines and show more context.");
            titleLabel.TextWrapping = TextWrapping.NoWrap;
            Layout(1200);
            Require(((TextBlock)normal.Child).Text == title, "Widening must restore the original title.");
            search.Markup = "Project <Bold>R&amp;D</Bold> — <Bold>2026</Bold>";
            Layout(1200);
            Require(matched.Text == "Project R&D — 2026" && matched.Inlines.OfType<Bold>()
                .Select(b => ((Run)b.Inlines.FirstInline).Text).SequenceEqual(new[] { "R&D", "2026" }),
                "Changing the title must replace both decoded highlight ranges.");
            const string hits = "<Bold>R&amp;D</Bold> — <Bold>2026</Bold>";
            foreach (var (before, after) in new[] { (title, title), ("", title), (title, "") })
            {
                search.Markup = before + hits + after;
                Layout(260);
                Require(matched.Text.StartsWith('…') == (before != "") && matched.Text.EndsWith('…') == (after != "")
                    && matched.Inlines.OfType<Bold>().Select(b => ((Run)b.Inlines.FirstInline).Text)
                        .SequenceEqual(new[] { "R&D", "2026" }),
                    "Trimming context must retain both hits and mark only clipped ends.");
                Layout(1800);
                Require(matched.Text == before + "R&D — 2026" + after, "Widening must restore both sides of a match.");
            }
            matched.LineHeight = 17;
            matched.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            matched.TextWrapping = TextWrapping.Wrap;
            search.Markup = title + hits + title;
            Layout(210);
            Require(matched.DesiredSize.Height is > 18 and <= 35 && matched.Text.Contains("R&D — 2026")
                && matched.Text.StartsWith('…') && matched.Text.EndsWith('…'),
                "Two-line trimming must keep both matches and clip the surrounding text.");
            matched.TextWrapping = TextWrapping.NoWrap;
            search.Markup = "<Bold>R&amp;D</Bold>" + title + "<Bold>2026</Bold>";
            Layout(125);
            Require(matched.Text.StartsWith("R&D") && matched.Text.EndsWith('…') && !matched.Text.Contains("2026"),
                "Distant matches must fall back to clipping around the first hit.");
            search.DataContext = null;
            search.Markup = "Recycled";
            Layout(200);
            Require(matched.Text == "Recycled" && !matched.Inlines.OfType<Bold>().Any() && search.FullTitle == null,
                "Recycled rows must discard stale highlights and tooltip text.");
            const string literal = "Docs <Bold>title</Bold> &amp; notes";
            row.FormattedTitle = literal;
            search.Markup = row.FormattedTitle;
            Layout(1200);
            Require(matched.Text == literal && !matched.Inlines.OfType<Bold>().Any(),
                "A title containing literal Bold tags must not be decoded as search markup.");
            typeof(AppWindowViewModel).GetProperty("Alias", System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic).SetValue(row, "<PlainText><Bold>Alias</Bold>");
            search.Markup = row.FormattedTitle;
            Layout(1200);
            Require(matched.Text == "<PlainText><Bold>Alias</Bold> — " + literal,
                "A literal prefix and alias must survive together with the original title.");
            var highlighter = new XamlHighlighter();
            var process = new TextBlock();
            FormattedTextAttribute.SetFormattedText(process, " <Bold>甲</Bold><Bold>👩‍💻</Bold>  B ");
            string ProcessText() => new TextRange(process.ContentStart, process.ContentEnd).Text;
            Require(ProcessText() == " 甲👩‍💻  B " && process.Inlines.OfType<Bold>()
                .Select(b => ((Run)b.Inlines.FirstInline).Text).SequenceEqual(new[] { "甲", "👩‍💻" }),
                $"Adjacent matches must retain their boundaries and spaces: '{ProcessText()}', Text='{process.Text}'.");
            foreach (string invalid in new[] { "<Bold>ok</Bold><Bold>open", "<Bold>x</Bold>]]>", "<Bold>\u0001</Bold>" })
            {
                FormattedTextAttribute.SetFormattedText(process, invalid);
                Require(ProcessText() == invalid && !process.Inlines.OfType<Bold>().Any(),
                    "Invalid markup must render in full without partial highlighting.");
            }
            search.Markup = "<Bold>one\r\ntwo</Bold> three";
            Layout(1200);
            Require(matched.Text == "one two three", "Preserve XML newline handling.");
            FormattedTextAttribute.SetFormattedText(process, highlighter.Highlight(
                new[] { new Switcheroo.Core.Matchers.StringPart(literal) }));
            Require(ProcessText() == literal &&
                !process.Inlines.OfType<Bold>().Any(), "An unmatched field must retain literal tags.");
            search.Markup = highlighter.Highlight(new[] { new Switcheroo.Core.Matchers.StringPart(literal),
                new Switcheroo.Core.Matchers.StringPart(" hit", true) });
            Layout(1200);
            Require(new TextRange(matched.ContentStart, matched.ContentEnd).Text == literal + " hit" &&
                ((Run)matched.Inlines.OfType<Bold>().Single().Inlines.FirstInline).Text == " hit",
                "Only actual matches should be bold next to literal markup.");
            TitleFormatter.Anonymize = true;
            Require(normal.FullTitle == null, "Anonymous windows must suppress the tooltip.");
            Console.WriteLine("PASS: smart title widths, highlights, graphemes, recycling and tooltip privacy");
        }
        finally
        {
            TitleFormatter.Anonymize = anonymous;
            fixture.Close();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
