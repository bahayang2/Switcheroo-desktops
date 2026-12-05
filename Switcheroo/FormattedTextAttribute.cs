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
            if (!formattedText.Contains("<Bold>"))
            {
                textBlock.Inlines.Clear();
                textBlock.Inlines.Add(new Run(formattedText));
                return;
            }

            textBlock.Inlines.Clear();
            try
            {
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
                                textBlock.Inlines.Add(new Bold(new Run(reader.ReadString())));
                                break;
                            case XmlNodeType.Text:
                            case XmlNodeType.SignificantWhitespace:
                            case XmlNodeType.Whitespace:
                                textBlock.Inlines.Add(new Run(reader.Value));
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
                textBlock.Inlines.Clear();
                textBlock.Inlines.Add(new Run(formattedText));
            }
        }
    }
}
