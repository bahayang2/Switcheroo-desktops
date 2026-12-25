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

using System.Collections.Generic;
using Switcheroo.Core.Matchers;

namespace Switcheroo.Core
{
    // Ranking needs every match, but only visible fields need text runs.
    internal struct HighlightParts(string text, bool[] hits)
    {
        public IList<StringPart> Parts
        {
            get
            {
                if (text == null) return field;
                if (hits == null)
                    Parts = [new StringPart(text)];
                else
                {
                    var parts = new List<StringPart>();
                    for (int i = 0; i < text.Length;)
                    {
                        int start = i++;
                        while (i < text.Length && hits[i] == hits[start]) i++;
                        parts.Add(new StringPart(text[start..i], hits[start]));
                    }
                    Parts = parts;
                }
                return field;
            }
            set
            {
                field = value;
                text = null;
                hits = null;
            }
        }
    }

    public class FilterResult<T> where T : IWindowText
    {
        internal HighlightParts Title, Process, Alias;
        public T AppWindow { get; set; }
        public IList<StringPart> TitleParts { get => Title.Parts; set => Title.Parts = value; }
        public IList<StringPart> ProcessParts { get => Process.Parts; set => Process.Parts = value; }
        public IList<StringPart> AliasParts { get => Alias.Parts; set => Alias.Parts = value; }
    }
}
