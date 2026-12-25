using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Switcheroo.Core;

namespace Switcheroo
{
    internal sealed class WindowSearchQuery
    {
        // An open quote consumes the rest of the input, just as it does for keyword matching.
        private static readonly Regex Tokens = new(@"(?:[^\s""]|""[^""]*""?)+", RegexOptions.NonBacktracking);
        private readonly List<string> _apps = new();
        private readonly List<(int? Number, string Name)> _desktops = new();
        private bool _here, _elsewhere;
        internal bool RelativeDesktop => _here || _elsewhere;
        private readonly List<string> _monitors = new();
        private bool _pinnedOnly;
        private bool _minimizedOnly, _restoredOnly;
        internal readonly record struct Filter(int Start, string Token, string Kind);
        internal List<Filter> Filters { get; } = new();

        internal WindowSearchQuery(string query)
        {
            Text = query;
            if (!query.Contains(':'))
                return;

            var terms = new List<string>();
            foreach (Match token in Tokens.Matches(query))
            {
                var value = token.Value;
                int colon = value.IndexOf(':');
                if (colon < 0)
                {
                    terms.Add(value);
                    continue;
                }

                var operand = value[(colon + 1)..];
                if (operand.Length >= 2 && operand[0] == '"' && operand[^1] == '"')
                    operand = operand[1..^1];
                if (operand.Length == 0 || operand.Contains('"'))
                {
                    terms.Add(value);
                    continue;
                }

                var kind = value[..colon].ToLowerInvariant();
                switch (kind)
                {
                    case "app": _apps.Add(operand); break;
                    case "desktop":
                        if (value.Equals("desktop:current", StringComparison.OrdinalIgnoreCase)) _here = true;
                        else if (value.Equals("desktop:other", StringComparison.OrdinalIgnoreCase)) _elsewhere = true;
                        else _desktops.Add(DesktopTarget(value));
                        break;
                    case "monitor": _monitors.Add(operand); break;
                    case "is" when operand.Equals("pinned", StringComparison.OrdinalIgnoreCase): _pinnedOnly = true; break;
                    case "is" when operand.Equals("minimized", StringComparison.OrdinalIgnoreCase): _minimizedOnly = true; break;
                    case "is" when operand.Equals("restored", StringComparison.OrdinalIgnoreCase): _restoredOnly = true; break;
                    default: terms.Add(value); continue;
                }
                Filters.Add(new Filter(token.Index, value, kind));
            }
            if (HasFilters)
                Text = string.Join(' ', terms);
        }

        internal string Text { get; }
        internal bool HasFilters => Filters.Count != 0;
        internal bool HasDesktopFilter => RelativeDesktop || _desktops.Count != 0;

        internal static (int? Number, string Name) DesktopTarget(string token)
        {
            var operand = token["desktop:".Length..];
            // Parse before removing quotes: desktop:"2" is a name, not a column.
            return int.TryParse(operand, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? (number, null) : (null, operand.Trim('"'));
        }

        // Include an unfinished quoted name while editing, without changing how searches parse it.
        private static readonly Regex Completion = new(
            @"(?:^|\s)(?<kind>app|desktop|monitor|is):(?<value>""[^""]*|[^\s""]*)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        internal static Filter? CompletionAt(string query, int caret)
        {
            if (caret == 0 || (caret < query.Length && !char.IsWhiteSpace(query[caret])) ||
                !query.AsSpan(0, caret).Contains(':'))
                return null;
            var match = Completion.Match(query[..caret]);
            if (!match.Success)
                return null;
            // Whitespace inside a quoted name is not a token boundary.
            if (caret < query.Length && query[match.Groups["value"].Index] == '"')
                return null;
            var kind = match.Groups["kind"];
            if (query[..kind.Index].Count(c => c == '"') % 2 != 0)
                return null;
            return new Filter(kind.Index, query[kind.Index..caret], kind.Value.ToLowerInvariant());
        }

        internal static string AppToken(string app) =>
            app.Any(char.IsWhiteSpace) ? $"app:\"{app}\"" : $"app:{app}";

        internal static string Replace(string query, Filter filter, string replacement, out int caret)
        {
            // Appending inside an unfinished phrase would make the new filter literal.
            if (filter.Token.Length == 0 && replacement.Length != 0 && query.Count(c => c == '"') % 2 != 0)
            {
                var updated = replacement + " " + query;
                caret = updated.Length;
                return updated;
            }
            var before = query[..filter.Start].TrimEnd();
            var after = query[(filter.Start + filter.Token.Length)..].TrimStart();
            if (before.Length != 0 && (replacement.Length != 0 || after.Length != 0))
                before += " ";
            if (replacement.Length != 0)
                before += replacement + " ";
            caret = before.Length;
            return before + after;
        }

        internal bool Matches(AppWindowViewModel row, VirtualDesktop desktop, int displayNumber, Guid? currentDesktop = null)
        {
            if (RelativeDesktop && (currentDesktop == null || desktop == null || desktop.Id == Guid.Empty ||
                (_here && desktop.Id != currentDesktop) || (_elsewhere && desktop.Id == currentDesktop)))
                return false;
            if (_pinnedOnly && !row.IsPinned)
                return false;
            if ((_minimizedOnly && !row.IsMinimized) || (_restoredOnly && row.IsMinimized))
                return false;
            foreach (var term in _monitors)
            {
                if (row.Monitor is not { } monitor)
                    return false;
                bool matches = term.Equals("current", StringComparison.OrdinalIgnoreCase) ? monitor.IsCurrent
                    : term.Equals("primary", StringComparison.OrdinalIgnoreCase) ? monitor.IsPrimary
                    : int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                        && number == monitor.Number;
                if (!matches) return false;
            }
            if (_apps.Count != 0)
            {
                var app = row.AppKey ?? row.ProcessTitle;
                if (app == null) return false;
                foreach (var term in _apps)
                    if (!app.Contains(term, StringComparison.OrdinalIgnoreCase)) return false;
            }
            foreach (var target in _desktops)
            {
                if (target.Number is int number ? number != displayNumber
                    : !string.Equals(desktop?.Name, target.Name, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
    }
}
