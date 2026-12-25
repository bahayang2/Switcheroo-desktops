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
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml;

namespace Switcheroo
{
    public class FormattedTextAttribute
    {
        public static readonly DependencyProperty FormattedTextProperty = DependencyProperty.RegisterAttached(
            "FormattedText",
            typeof (string),
            typeof (FormattedTextAttribute),
            new UIPropertyMetadata("", FormattedTextChanged));

        public static void SetFormattedText(DependencyObject textBlock, string value)
        {
            textBlock.SetValue(FormattedTextProperty, value);
        }

        public static string GetFormattedText(DependencyObject textBlock)
        {
            return (string) textBlock.GetValue(FormattedTextProperty);
        }

        private static void FormattedTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var textBlock = d as TextBlock;
            if (textBlock == null)
            {
                return;
            }

            var formattedText = (string) e.NewValue ?? string.Empty;
            textBlock.Inlines.Clear();
            if (!formattedText.Contains("<Bold>"))
            {
                textBlock.Inlines.Add(new Run(formattedText));
                return;
            }

            foreach (var (text, bold) in ParseMarkup(formattedText))
            {
                var run = new Run(text);
                textBlock.Inlines.Add(bold ? new Bold(run) : run);
            }
        }

        private static bool TryReadSimpleRuns(string value, List<(string, bool)> parts)
        {
            // Leave entity decoding, newline normalization and other XML syntax to XmlReader.
            if (value.Contains('&') || value.Contains('\r') || value.Contains("]]>")) return false;
            XmlConvert.VerifyXmlChars(value);
            int start = 0, end;
            bool bold = false;
            while ((end = value.IndexOf('<', start)) >= 0)
            {
                string tag = bold ? "</Bold>" : "<Bold>";
                if (!value.AsSpan(end).StartsWith(tag, StringComparison.Ordinal)) return false;
                if (bold || end > start) parts.Add((value[start..end], bold));
                start = end + tag.Length;
                bold = !bold;
            }
            if (bold) return false;
            if (start < value.Length) parts.Add((value[start..], false));
            return true;
        }

        internal static List<(string Text, bool Bold)> ParseMarkup(string formattedText)
        {
            const string prefix = Core.XamlHighlighter.LiteralPrefix;
            if (formattedText.StartsWith(prefix, StringComparison.Ordinal))
                return [(formattedText[prefix.Length..], false)];
            var parts = new List<(string, bool)>();
            try
            {
                if (TryReadSimpleRuns(formattedText, parts)) return parts;
                parts.Clear();
                // XamlHighlighter emits escaped text and <Bold> runs only.
                using (var reader = XmlReader.Create(new StringReader(formattedText), new XmlReaderSettings
                {
                    ConformanceLevel = ConformanceLevel.Fragment,
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                }))
                {
                    while (reader.Read())
                    {
                        switch (reader.NodeType)
                        {
                            case XmlNodeType.Element:
                                if (reader.Name != "Bold" || reader.HasAttributes)
                                    throw new XmlException("Unexpected highlight markup.");
                                parts.Add((reader.ReadString(), true));
                                break;
                            case XmlNodeType.Text:
                            case XmlNodeType.SignificantWhitespace:
                            case XmlNodeType.Whitespace:
                                parts.Add((reader.Value, false));
                                break;
                            case XmlNodeType.EndElement:
                                break;
                            default:
                                throw new XmlException("Unexpected highlight markup.");
                        }
                    }
                }
            }
            catch (XmlException)
            {
                parts.Clear();
                parts.Add((formattedText, false));
            }
            return parts;
        }
    }
}
