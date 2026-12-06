using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using Switcheroo.Core.Highlighting;
using Switcheroo.Properties;
using MatchType = Switcheroo.Core.Highlighting.MatchType;

namespace Switcheroo.Highlighting
{
    public class HighlightService
    {
        private static readonly XmlSerializer _serializer = new XmlSerializer(typeof(List<HighlightRule>));
        
        public List<HighlightRule> Rules { get; private set; }
        public event EventHandler RulesChanged;
        internal event Action<string> SaveFailed;

        public HighlightService()
        {
            LoadRules();
        }

        private void LoadRules()
        {
            var data = Settings.Default.HighlightRules;
            if (string.IsNullOrEmpty(data))
            {
                Rules = new List<HighlightRule>();
                return;
            }

            try
            {
                using (var reader = new StringReader(data))
                {
                    Rules = (List<HighlightRule>)_serializer.Deserialize(reader);
                    // Older portable builds compiled the UTF-8 presets as Windows-1252.
                    // Repair only those exact values; custom markers stay untouched.
                    foreach (var rule in Rules)
                    {
                        switch (rule.Marker)
                        {
                            case "\u00F0\u0178\u0161\u00A9": rule.Marker = "\U0001F6A9"; break;
                            case "\u00E2\u00AD\u0090": rule.Marker = "\u2B50"; break;
                            case "\u00E2\u0161\u00A0\u00EF\u00B8\u008F": rule.Marker = "\u26A0\uFE0F"; break;
                            case "\u00F0\u0178\u201D\u00A5": rule.Marker = "\U0001F525"; break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Error loading highlight rules: " + ex.Message);
                Rules = new List<HighlightRule>();
            }
        }

        private bool SaveRules()
        {
            var previous = Settings.Default.HighlightRules;
            try
            {
                var portable = Settings.Default.Properties[nameof(Settings.HighlightRules)].Provider as PortableSettingsProvider;
                if (portable?.WriteBlockReason is string blocked)
                    throw new InvalidOperationException(blocked);
                using (var writer = new StringWriter())
                {
                    _serializer.Serialize(writer, Rules);
                    Settings.Default.HighlightRules = writer.ToString();
                    Settings.Default.Save();
                    if (portable?.LastSaveError is string error)
                        throw new IOException(error);
                }
            }
            catch (Exception ex) when (PortableSettingsProvider.IsSettingsError(ex) || ex is System.Configuration.ConfigurationErrorsException)
            {
                Settings.Default.HighlightRules = previous;
                SaveFailed?.Invoke(ex.Message);
                return false;
            }
            RulesChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public HighlightRule FindMatch(string processName) =>
            Rules.FirstOrDefault(rule => HighlightMatcher.IsMatch(rule, processName));

        internal void ToggleProcessHighlight(string processName, HighlightPreset preset)
        {
            processName = processName?.Trim();
            if (string.IsNullOrEmpty(processName))
                return;

            var current = FindMatch(processName);
            var updated = new HighlightRule
            {
                Name = current?.Name ?? processName,
                MatchType = MatchType.ProcessName,
                Argument = processName,
                ColorHex = current?.ColorHex ?? "#00000000",
                Marker = current?.Marker
            };
            if (preset.Color is { } color)
                updated.ColorHex = string.Equals(updated.ColorHex, color.ToString(), StringComparison.OrdinalIgnoreCase)
                    ? "#00000000" : color.ToString();
            else
                updated.Marker = updated.Marker == preset.Marker ? null : preset.Marker;

            if (current == null)
            {
                AddRule(updated);
                return;
            }
            updated.Id = current.Id;
            // An empty winning rule must still mask any lower-priority rule for this process.
            if (string.IsNullOrEmpty(updated.Marker) && updated.ColorHex.StartsWith("#00", StringComparison.Ordinal) &&
                !Rules.Any(rule => rule != current && HighlightMatcher.IsMatch(rule, processName)))
                RemoveRule(current);
            else
                ReplaceRule(current, updated);
        }

        public bool AddRule(HighlightRule rule)
        {
            Rules.Add(rule);
            if (SaveRules()) return true;
            Rules.RemoveAt(Rules.Count - 1);
            return false;
        }

        public bool ReplaceRule(HighlightRule original, HighlightRule replacement)
        {
            var index = Rules.IndexOf(original);
            if (index < 0) return false;
            Rules[index] = replacement;
            if (SaveRules()) return true;
            Rules[index] = original;
            return false;
        }

        public bool RemoveRule(HighlightRule rule)
        {
            var index = Rules.IndexOf(rule);
            if (index < 0) return false;
            Rules.RemoveAt(index);
            if (SaveRules()) return true;
            Rules.Insert(index, rule);
            return false;
        }

        public void MoveRuleUp(HighlightRule rule)
        {
            int index = Rules.IndexOf(rule);
            if (index > 0)
            {
                Rules.RemoveAt(index);
                Rules.Insert(index - 1, rule);
                if (!SaveRules())
                {
                    Rules.RemoveAt(index - 1);
                    Rules.Insert(index, rule);
                }
            }
        }

        public void MoveRuleDown(HighlightRule rule)
        {
            int index = Rules.IndexOf(rule);
            if (index >= 0 && index < Rules.Count - 1)
            {
                Rules.RemoveAt(index);
                Rules.Insert(index + 1, rule);
                if (!SaveRules())
                {
                    Rules.RemoveAt(index + 1);
                    Rules.Insert(index, rule);
                }
            }
        }
    }
}
