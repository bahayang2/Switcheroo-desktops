/*
 * Switcheroo - The incremental-search task switcher for Windows.
 * https://github.com/coezbek/switcheroo
 * Copyright 2009, 2010 James Sulak
 * Copyright 2014 Regin Larsen
 * 
 * Switcheroo is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * Switcheroo is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with Switcheroo.  If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Switcheroo.Core.Matchers;

namespace Switcheroo.Core
{
    public class WindowFilterer
    {
        public IEnumerable<FilterResult<T>> Filter<T>(WindowFilterContext<T> context, string query) where T : IWindowText
        {
            var filterText = query;
            string processFilterText = null;

            var queryParts = query.Split(new [] {'.'}, 2);

            if (queryParts.Length == 2)
            {
                processFilterText = queryParts[0];
                if (processFilterText.Length == 0)
                {
                    processFilterText = context.ForegroundWindowProcessTitle;
                }

                filterText = queryParts[1];
            }

            return context.Windows.Select(window =>
            {
                var title = window.WindowTitle;
                var alias = window.WindowAlias;
                var process = window.ProcessTitle;
                var titleResults = Score(title, filterText);
                var processResults = Score(process, processFilterText ?? filterText);
                int titleRank = Rank(title, filterText, titleResults);
                if (!string.IsNullOrEmpty(alias))
                    titleRank = Math.Max(titleRank, Rank(alias, filterText, Score(alias, filterText)));
                int processRank = Rank(process, processFilterText ?? filterText, processResults);
                int rank = processFilterText == null ? Math.Max(titleRank, processRank)
                    : titleRank == 0 || processRank == 0 ? 0 : titleRank * 5 + processRank;
                return (rank, result: new FilterResult<T>
                {
                    AppWindow = window,
                    WindowTitleMatchResults = titleResults,
                    ProcessTitleMatchResults = processResults
                });
            })
            .Where(match => match.rank > 0)
            .OrderByDescending(match => match.rank)
            .ThenBy(match => context.RecentIndex?.Invoke(match.result.AppWindow) ?? 0)
            .Select(match => match.result);
        }

        private static int Rank(string value, string pattern, List<MatchResult> matches)
        {
            if (string.IsNullOrEmpty(pattern)) return 1;
            if (value == null) return 0;
            if (value.Equals(pattern, StringComparison.OrdinalIgnoreCase)) return 4;
            if (value.StartsWith(pattern, StringComparison.OrdinalIgnoreCase)) return 3;
            if (value.Contains(pattern, StringComparison.OrdinalIgnoreCase)) return 2;
            return matches.Any(match => match.Matched) ? 1 : 0;
        }

        private static List<MatchResult> Score(string title, string filterText)
        {
            var startsWithMatcher = new StartsWithMatcher();
            var containsMatcher = new ContainsMatcher();
            var significantCharactersMatcher = new SignificantCharactersMatcher();
            var individualCharactersMatcher = new IndividualCharactersMatcher();

            var results = new List<MatchResult>
            {
                startsWithMatcher.Evaluate(title, filterText),
                significantCharactersMatcher.Evaluate(title, filterText),
                containsMatcher.Evaluate(title, filterText),
                individualCharactersMatcher.Evaluate(title, filterText)
            };

            return results;
        }
    }

    public class WindowFilterContext<T> where T : IWindowText
    {
        public Func<T, int> RecentIndex { get; set; }
        public string ForegroundWindowProcessTitle { get; set; }
        public IEnumerable<T> Windows { get; set; } 
    }
}
