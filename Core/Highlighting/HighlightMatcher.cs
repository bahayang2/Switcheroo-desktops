using System;

namespace Switcheroo.Core.Highlighting
{
    public static class HighlightMatcher
    {
        public static bool IsMatch(HighlightRule rule, string processName) =>
            rule.MatchType == MatchType.ProcessName &&
            !string.IsNullOrWhiteSpace(processName) &&
            string.Equals(rule.Argument?.Trim(), processName.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
