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
            var (literal, terms, process) = Parse(context, query);
            return context.Windows.Select(window =>
            {
                if (literal != null)
                {
                    var natural = Match(window, literal, null, ranked: true);
                    if (natural.Matched)
                    {
                        natural.Score += 20 * terms.Length + 5;
                        return natural;
                    }
                }
                return Match(window, terms, process, ranked: true);
            })
                .Where(match => match.Matched)
                .OrderByDescending(match => match.Score)
                .ThenBy(match => context.RecentIndex?.Invoke(match.Result.AppWindow) ?? 0)
                .Select(match => match.Result);
        }

        public IEnumerable<T> Candidates<T>(WindowFilterContext<T> context, string query) where T : IWindowText
        {
            var (literal, terms, process) = Parse(context, query);
            return context.Windows.Where(window =>
                (literal != null && Match(window, literal, null, ranked: false).Matched) ||
                Match(window, terms, process, ranked: false).Matched);
        }

        private readonly record struct ProcessScope(string Name, bool Foreground);

        private static (Term[] Literal, Term[] Terms, ProcessScope? Process) Parse<T>(WindowFilterContext<T> context, string query)
            where T : IWindowText
        {
            query = query.Trim();
            // A leading dot always scopes to the foreground process. An embedded
            // dot may instead belong to a filename, version or hostname.
            int dot = query.IndexOf('.');
            ProcessScope? process = null;
            Term[] literal = null;
            if (dot >= 0 && !query.StartsWith('-') && !query[..dot].Any(c => c == '"' || char.IsWhiteSpace(c)))
            {
                if (dot > 0 && dot + 1 < query.Length && query[dot + 1] != '"')
                {
                    literal = ParseTerms(query).ToArray();
                    literal[0] = literal[0] with { Literal = true };
                }
                var name = dot == 0
                    ? context.ForegroundWindowProcessTitle ?? context.GetForegroundWindowProcessTitle?.Invoke() ?? ""
                    : query[..dot];
                process = new ProcessScope(name, dot == 0);
                query = query[(dot + 1)..];
            }
            return (literal, ParseTerms(query).ToArray(), process);
        }

        private readonly record struct Term(string Text, bool Literal, bool Exclude);

        private static IEnumerable<Term> ParseTerms(string query)
        {
            for (int i = 0; i < query.Length;)
            {
                if (char.IsWhiteSpace(query[i])) { i++; continue; }
                bool exclude = query[i] == '-' && i + 1 < query.Length && !char.IsWhiteSpace(query[i + 1]);
                if (exclude) i++;
                bool quoted = query[i] == '"';
                if (quoted) i++;
                int start = i;
                while (i < query.Length && (quoted ? query[i] != '"' : !char.IsWhiteSpace(query[i]))) i++;
                if (i > start) yield return new Term(query[start..i], quoted || exclude, exclude);
                if (quoted && i < query.Length) i++;
            }
        }

        private static (bool Matched, int Score, FilterResult<T> Result) Match<T>(T window, Term[] terms, ProcessScope? process, bool ranked)
            where T : IWindowText
        {
            var processTitle = window.ProcessTitle;
            var app = new Field(processTitle, ranked);
            int score = 0;
            if (process is { Name.Length: > 0 } scope)
            {
                if (scope.Foreground && !scope.Name.Equals(processTitle, StringComparison.OrdinalIgnoreCase))
                    return default;
                score = app.Find(new Term(scope.Name, false, false));
                if (score == 0) return default;
            }
            var title = new Field(window.WindowTitle, ranked);
            var alias = new Field(window.WindowAlias, ranked);
            foreach (var term in terms)
            {
                if (!ranked)
                {
                    bool found = title.Find(term) != 0 || alias.Find(term) != 0 || (process == null && app.Find(term) != 0);
                    if (term.Exclude == found) return default;
                    continue;
                }
                int rank = Math.Max(title.Find(term), alias.Find(term));
                if (process == null) rank = Math.Max(rank, app.Find(term));
                if (term.Exclude ? rank != 0 : rank == 0) return default;
                score += rank * 5;
            }
            if (!ranked) return (true, 0, null);
            return (true, score, new FilterResult<T>
            {
                AppWindow = window, TitleParts = title.Parts(), ProcessParts = app.Parts(), AliasParts = alias.Parts()
            });
        }

        // Keep one union of hit positions so overlapping words never duplicate text.
        private struct Field(string value, bool ranked)
        {
            private bool[] _hits;

            public int Find(Term term)
            {
                if (value == null || term.Text.Length > value.Length) return 0;
                int index = value.IndexOf(term.Text, StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                {
                    if (!ranked) return 1;
                    if (!term.Exclude)
                    {
                        _hits ??= new bool[value.Length];
                        for (int pos = index; pos >= 0; pos = value.IndexOf(term.Text, pos + term.Text.Length, StringComparison.OrdinalIgnoreCase))
                            Array.Fill(_hits, true, pos, term.Text.Length);
                    }
                    return index != 0 ? 2 : value.Length == term.Text.Length ? 4 : 3;
                }
                if (term.Literal || !FindSubsequence(term.Text, null)) return 0;
                if (ranked)
                {
                    _hits ??= new bool[value.Length];
                    FindSubsequence(term.Text, _hits);
                }
                return 1;
            }

            // Only mark a complete match: a failed prefix must not leak into other highlights.
            private bool FindSubsequence(string text, bool[] hits)
            {
                int next = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    int offset = value.AsSpan(next).IndexOf(text.AsSpan(i, 1), StringComparison.OrdinalIgnoreCase);
                    if (offset < 0) return false;
                    next += offset;
                    if (hits != null) hits[next] = true;
                    next++;
                }
                return true;
            }

            public IList<StringPart> Parts()
            {
                if (_hits == null) return [new StringPart(value ?? "")];
                var parts = new List<StringPart>();
                for (int i = 0; i < value.Length;)
                {
                    int start = i++;
                    while (i < value.Length && _hits[i] == _hits[start]) i++;
                    parts.Add(new StringPart(value[start..i], _hits[start]));
                }
                return parts;
            }
        }
    }

    public class WindowFilterContext<T> where T : IWindowText
    {
        public Func<T, int> RecentIndex { get; set; }
        public string ForegroundWindowProcessTitle { get; set; }
        public Func<string> GetForegroundWindowProcessTitle { get; set; }
        public IEnumerable<T> Windows { get; set; } 
    }
}
