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
using System.Linq;
using System.Text;
using System.Xml;
using Switcheroo.Core.Matchers;

namespace Switcheroo.Core
{
    public class XamlHighlighter
    {
        // Generated fragments always escape literal '<', so this prefix cannot start a highlighted run.
        public const string LiteralPrefix = "<PlainText>";

        public static string Literal(string value) =>
            value?.Contains("<Bold>") == true ? LiteralPrefix + value : value;

        public string Highlight(IEnumerable<StringPart> stringParts)
        {
            if (stringParts == null) return string.Empty;

            var parts = stringParts as IList<StringPart> ?? stringParts.ToArray();
            if (parts.Count == 1 && !parts[0].IsMatch) return Literal(parts[0].Value ?? "");
            if (parts.All(p => !p.IsMatch)) return Literal(string.Concat(parts.Select(p => p.Value)));

            var markup = new StringBuilder();
            try
            {
                foreach (var part in parts)
                {
                    var text = XmlConvert.VerifyXmlChars(part.Value ?? "");
                    if (part.IsMatch) markup.Append("<Bold>");
                    markup.Append(text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"));
                    if (part.IsMatch) markup.Append("</Bold>");
                }
                return markup.ToString();
            }
            catch (XmlException)
            {
                // Native window titles can contain characters that XML cannot represent.
                return Literal(string.Concat(parts.Select(p => p.Value)));
            }
        }
    }
}
