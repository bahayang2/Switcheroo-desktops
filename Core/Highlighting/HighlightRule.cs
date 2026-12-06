using System;
using System.Xml.Serialization;

namespace Switcheroo.Core.Highlighting
{
    public enum MatchType
    {
        ProcessName,
        // Kept so saved rules can be reassigned without losing their marker or color.
        WindowTitleRegex,
        WindowClass
    }

    [Serializable]
    public class HighlightRule
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; }

        public MatchType MatchType { get; set; }

        public string Argument { get; set; }

        // Visuals
        public string ColorHex { get; set; } // #RRGGBB or #AARRGGBB
        public string Marker { get; set; } // Text/Emoji

        [XmlIgnore]
        public bool NeedsProcessName => MatchType != MatchType.ProcessName || string.IsNullOrWhiteSpace(Argument);
    }
}
