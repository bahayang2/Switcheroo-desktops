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
        private static readonly Regex Tokens = new(@"(?:[^\s""]|""[^""]*"")+|\S+", RegexOptions.NonBacktracking);
        private readonly List<string> _apps = new();
        private readonly List<string> _desktops = new();
        private bool _pinnedOnly;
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
                    case "desktop": _desktops.Add(operand); break;
                    case "is" when operand.Equals("pinned", StringComparison.OrdinalIgnoreCase): _pinnedOnly = true; break;
                    default: terms.Add(value); continue;
                }
                Filters.Add(new Filter(token.Index, value, kind));
            }
            if (HasFilters)
                Text = string.Join(' ', terms);
        }

        internal string Text { get; }
        internal bool HasFilters => _apps.Count != 0 || _desktops.Count != 0 || _pinnedOnly;
        internal bool HasDesktopFilter => _desktops.Count != 0;

        // Include an unfinished quoted name while editing, without changing how searches parse it.
        private static readonly Regex Completion = new(
            @"(?:^|\s)(?<kind>app|desktop):(?<value>""[^""]*|[^\s""]*)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        internal static Filter? CompletionAt(string query, int caret)
        {
            if (caret == 0 || (caret < query.Length && !char.IsWhiteSpace(query[caret])))
                return null;
            var match = Completion.Match(query[..caret]);
            if (!match.Success)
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
            var before = query[..filter.Start].TrimEnd();
            var after = query[(filter.Start + filter.Token.Length)..].TrimStart();
            if (before.Length != 0 && (replacement.Length != 0 || after.Length != 0))
                before += " ";
            if (replacement.Length != 0)
                before += replacement + " ";
            caret = before.Length;
            return before + after;
        }

        internal bool Matches(AppWindowViewModel row, VirtualDesktop desktop, int displayNumber)
        {
            if (_pinnedOnly && !row.IsPinned)
                return false;
            if (_apps.Count != 0)
            {
                var app = row.AppKey ?? row.ProcessTitle;
                if (app == null || !_apps.All(term => app.Contains(term, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
            return _desktops.All(term => int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? number == displayNumber
                : string.Equals(desktop?.Name, term, StringComparison.OrdinalIgnoreCase));
        }
    }
}
