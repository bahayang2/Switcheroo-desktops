using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using Switcheroo.Core.Highlighting;
using Switcheroo.Properties;

namespace Switcheroo.Highlighting
{
    public class HighlightService
    {
        private static readonly XmlSerializer _serializer = new XmlSerializer(typeof(List<HighlightRule>));
        
        private readonly HighlightMatcher _matcher = new HighlightMatcher();
        private readonly HashSet<HighlightRule> _timedOutThisPass = new HashSet<HighlightRule>();
        private readonly Dictionary<HighlightRule, string> _reportedTimeouts = new Dictionary<HighlightRule, string>();

        public List<HighlightRule> Rules { get; private set; }
        public event EventHandler RulesChanged;
        internal event Action<HighlightRule> RuleTimedOut;
        internal event Action<string> SaveFailed;

        internal void BeginMatchPass()
        {
            _timedOutThisPass.Clear();
        }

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

        public HighlightRule FindMatch(string processTitle, string windowTitle, string className)
        {
            foreach (var rule in Rules)
            {
                if (_timedOutThisPass.Contains(rule))
                    continue;
                try
                {
                    if (_matcher.IsMatch(rule, processTitle, windowTitle, className))
                        return rule;
                }
                catch (RegexMatchTimeoutException)
                {
                    _timedOutThisPass.Add(rule);
                    if (!_reportedTimeouts.TryGetValue(rule, out var pattern) || pattern != rule.Argument)
                    {
                        _reportedTimeouts[rule] = rule.Argument;
                        RuleTimedOut?.Invoke(rule);
                    }
                }
            }
            return null;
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
            if (SaveRules())
            {
                _timedOutThisPass.Remove(original);
                if (original.Argument == replacement.Argument && original.MatchType == replacement.MatchType &&
                    _reportedTimeouts.TryGetValue(original, out var warned))
                    _reportedTimeouts[replacement] = warned;
                _reportedTimeouts.Remove(original);
                return true;
            }
            Rules[index] = original;
            return false;
        }

        public bool RemoveRule(HighlightRule rule)
        {
            var index = Rules.IndexOf(rule);
            if (index < 0) return false;
            Rules.RemoveAt(index);
            if (SaveRules())
            {
                _reportedTimeouts.Remove(rule);
                _timedOutThisPass.Remove(rule);
                return true;
            }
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
