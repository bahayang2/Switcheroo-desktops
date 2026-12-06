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

                switch (value[..colon].ToLowerInvariant())
                {
                    case "app": _apps.Add(operand); break;
                    case "desktop": _desktops.Add(operand); break;
                    case "is" when operand.Equals("pinned", StringComparison.OrdinalIgnoreCase): _pinnedOnly = true; break;
                    default: terms.Add(value); break;
                }
            }
            if (HasFilters)
                Text = string.Join(' ', terms);
        }

        internal string Text { get; }
        internal bool HasFilters => _apps.Count != 0 || _desktops.Count != 0 || _pinnedOnly;
        internal bool HasDesktopFilter => _desktops.Count != 0;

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
