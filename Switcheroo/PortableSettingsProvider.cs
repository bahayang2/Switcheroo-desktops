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
using System.Collections.Specialized;
using System.ComponentModel;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;
using Switcheroo.Core.Highlighting;
using Switcheroo.Properties;

namespace Switcheroo
{
    // From https://github.com/crdx/PortableSettingsProvider (MIT License)
    public sealed class PortableSettingsProvider : SettingsProvider, IApplicationSettingsProvider
    {
        private const int MaxFileSize = 4 * 1024 * 1024;
        private const int MaxEmbeddedSize = 1024 * 1024;
        private const int MaxXmlDepth = 16;
        private static readonly XmlSerializer PinSerializer = new XmlSerializer(typeof(StringCollection));
        private static readonly XmlSerializer HighlightSerializer = new XmlSerializer(typeof(List<HighlightRule>));
        private readonly object _gate = new object();
        private readonly string _filePath;
        private readonly string _machine;
        private XmlDocument _sessionSettings;
        private bool _recoveryReadOnly;
        private bool _restartPending;
        private string _recoveryNotice;

        public PortableSettingsProvider() : this(
            Path.ChangeExtension(Application.ExecutablePath, ".settings"), Environment.MachineName)
        {
        }

        internal PortableSettingsProvider(string filePath, string machine)
        {
            _filePath = Path.GetFullPath(filePath);
            _machine = machine.ToLowerInvariant();
        }

        private string BackupPath => _filePath + ".bak";
        public override string ApplicationName { get => Path.GetFileNameWithoutExtension(_filePath); set { } }
        public override string Name => nameof(PortableSettingsProvider);

        public override void Initialize(string name, NameValueCollection config)
        {
            base.Initialize(Name, config);
        }

        internal string LastSaveError { get; private set; }

        internal string RecoveryNotice
        {
            get { lock (_gate) { EnsureLoaded(); return _restartPending ? null : _recoveryNotice; } }
        }

        internal string WriteBlockReason
        {
            get
            {
                lock (_gate)
                {
                    EnsureLoaded();
                    if (_restartPending)
                        return "Restart Switcheroo to apply the imported or restored settings before saving more changes.";
                    return _recoveryReadOnly ? "Settings are read-only until you import or restore a valid file and restart Switcheroo." : null;
                }
            }
        }

        internal bool CanRestoreBackup
        {
            get { lock (_gate) { return !_restartPending && ReadFile(BackupPath).Document != null; } }
        }

        internal static void VerifyFile(string path)
        {
            RequireValid(ReadFile(path));
        }

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection properties)
        {
            lock (_gate)
            {
                EnsureLoaded();
                var values = new SettingsPropertyValueCollection();
                foreach (SettingsProperty property in properties)
                {
                    var node = FindSetting(GetScope(_sessionSettings, property, false), property.Name);
                    var value = new SettingsPropertyValue(property);
                    if (node != null)
                        value.SerializedValue = node.InnerText;
                    values.Add(value);
                }
                return values;
            }
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection values)
        {
            SaveSession(document =>
            {
                foreach (SettingsPropertyValue value in values)
                {
                    if (value.SerializedValue == null)
                        continue;
                    var text = value.SerializedValue as string;
                    if (text == null)
                        throw new InvalidDataException("Unsupported serialization for " + value.Name + ".");
                    SetValue(document, value.Property, text);
                }
            });
        }

        public void Reset(SettingsContext context)
        {
            SaveSession(document =>
            {
                Child(document.DocumentElement, "globalSettings")?.RemoveAll();
                Child(Child(document.DocumentElement, "localSettings"), _machine)?.RemoveAll();
            });
        }

        public SettingsPropertyValue GetPreviousVersion(SettingsContext context, SettingsProperty property)
        {
            return new SettingsPropertyValue(property);
        }

        public void Upgrade(SettingsContext context, SettingsPropertyCollection properties) { }

        internal void ExportSettings(string path)
        {
            lock (_gate)
            {
                path = CheckExternalPath(path);
                EnsureLoaded();
                // Export the next-start settings if an import/restore was already committed.
                var document = (XmlDocument)(_restartPending ? RequireValid(ReadFile(_filePath)) : _sessionSettings).CloneNode(true);
                var local = Child(document.DocumentElement, "localSettings");
                foreach (var profile in Elements(local).Where(node => node.Name != _machine).ToArray())
                    local.RemoveChild(profile);
                foreach (SettingsProperty property in Settings.Default.Properties)
                {
                    if (FindSetting(GetScope(document, property, false), property.Name) == null &&
                        property.DefaultValue is string defaultValue)
                        SetValue(document, property, defaultValue);
                }
                // Never overwrite any existing file, even via an alias to a reserved path.
                Commit(path, document, temporary => File.Move(temporary, path));
            }
        }

        internal void ImportSettings(string path)
        {
            lock (_gate)
            {
                ThrowIfPending();
                path = CheckExternalPath(path);
                var document = RequireValid(ReadFile(path));
                var local = Child(document.DocumentElement, "localSettings");
                var profiles = Elements(local).ToArray();
                var profile = Child(local, _machine);
                if (profile == null && profiles.Length > 1)
                    throw new InvalidDataException("This file contains multiple other computer profiles. Export from the computer whose settings you want to import.");
                if (profile == null && profiles.Length == 1)
                {
                    profile = document.CreateElement(_machine);
                    foreach (var setting in Elements(profiles[0]))
                        profile.AppendChild(setting.CloneNode(true));
                    local.ReplaceChild(profile, profiles[0]);
                }
                if (!Elements(profile).Concat(Elements(Child(document.DocumentElement, "globalSettings")))
                        .Any(setting => Settings.Default.Properties[setting.GetAttribute("name")] != null))
                    throw new InvalidDataException("This file has no Switcheroo settings for the selected computer.");
                ReplaceForNextStart(document, false);
            }
        }

        internal void RestoreBackup()
        {
            lock (_gate)
            {
                ThrowIfPending();
                ReplaceForNextStart(RequireValid(ReadFile(BackupPath)), true);
            }
        }

        private void EnsureLoaded()
        {
            if (_sessionSettings != null)
                return;
            var primary = ReadFile(_filePath);
            if (primary.Document != null)
            {
                _sessionSettings = primary.Document;
                return;
            }

            var backup = ReadFile(BackupPath);
            _sessionSettings = backup.Document ?? BlankDocument();
            _recoveryReadOnly = primary.Error != null || backup.Exists;
            if (_recoveryReadOnly)
            {
                _recoveryNotice = backup.Document != null
                    ? "The main settings file could not be loaded. Switcheroo is using the last good backup without changing either file."
                    : "No valid settings file could be loaded. Switcheroo is using defaults without replacing the existing files.";
                Console.WriteLine(_recoveryNotice + " " + (primary.Error ?? backup.Error)?.Message);
            }
        }

        private void SaveSession(Action<XmlDocument> modify)
        {
            lock (_gate)
            {
                try
                {
                    var blocked = WriteBlockReason;
                    if (blocked != null)
                        throw new InvalidOperationException(blocked);
                    var current = ReadFile(_filePath);
                    // Do not overwrite a file damaged or removed since startup.
                    if (current.Error != null || (!current.Exists && ReadFile(BackupPath).Exists))
                        throw new IOException("The active settings file changed or became unreadable. Restart Switcheroo to check recovery options.", current.Error);
                    var next = (XmlDocument)(current.Document ?? _sessionSettings).CloneNode(true);
                    modify(next);
                    if (current.Document != null && EquivalentSettings(current.Document.DocumentElement, next.DocumentElement))
                    {
                        _sessionSettings = current.Document;
                        LastSaveError = null;
                        return;
                    }
                    Commit(_filePath, next, temporary =>
                    {
                        if (current.Exists)
                            File.Replace(temporary, _filePath, BackupPath);
                        else
                            File.Move(temporary, _filePath);
                    });
                    _sessionSettings = next;
                    LastSaveError = null;
                }
                catch (Exception ex) when (IsSettingsError(ex))
                {
                    LastSaveError = ex.Message;
                    Console.WriteLine("Could not save portable settings: " + LastSaveError);
                }
            }
        }

        private static bool EquivalentSettings(XmlElement first, XmlElement second)
        {
            if (first.HasAttribute("name"))
                return NormalizeLineEndings(first.InnerText) == NormalizeLineEndings(second.InnerText);
            // In a validated tree the sibling section, profile and setting keys are unique.
            var left = Elements(first).ToArray();
            var right = Elements(second).ToDictionary(NodeKey, StringComparer.OrdinalIgnoreCase);
            if (left.Length != right.Count)
                return false;
            return left.All(element => right.TryGetValue(NodeKey(element), out var other) &&
                element.Name == other.Name && EquivalentSettings(element, other));
        }

        private static string NodeKey(XmlElement element)
        {
            return element.HasAttribute("name") ? element.GetAttribute("name") : element.Name;
        }

        private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n").Replace("\r", "\n");

        private void ThrowIfPending()
        {
            if (_restartPending)
                throw new InvalidOperationException(WriteBlockReason);
        }

        private void ReplaceForNextStart(XmlDocument next, bool restoring)
        {
            EnsureLoaded();
            var current = ReadFile(_filePath);
            var privilege = Settings.Default.Properties[nameof(Settings.RunAsAdmin)];
            var localPrivilege = FindSetting(GetScope(_sessionSettings, privilege, false), privilege.Name);
            SetValue(next, privilege, localPrivilege?.InnerText ?? (string)privilege.DefaultValue);

            Commit(_filePath, next, temporary =>
            {
                if (!current.Exists)
                    File.Move(temporary, _filePath);
                else if (current.Document == null)
                {
                    // Archive the exact damaged bytes; never rotate them over the good backup.
                    File.Replace(temporary, _filePath, _filePath + ".corrupt-" + Guid.NewGuid().ToString("N"));
                }
                else
                {
                    // Restoring should keep the known-good recovery point and preserve the file it replaces.
                    File.Replace(temporary, _filePath,
                        restoring ? _filePath + ".previous-" + Guid.NewGuid().ToString("N") : BackupPath);
                }
            });
            _restartPending = true;
        }

        private string CheckExternalPath(string path)
        {
            path = Path.GetFullPath(path);
            var filename = Path.GetFileName(path).TrimEnd('.', ' ');
            var activeFilename = Path.GetFileName(_filePath);
            if (filename.Equals(activeFilename, StringComparison.OrdinalIgnoreCase) ||
                filename.StartsWith(activeFilename + ".", StringComparison.OrdinalIgnoreCase) ||
                filename.IndexOf(':') >= 0 ||
                (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new InvalidDataException("Choose a separate file, not an active, backup, or recovery settings file.");
            return path;
        }

        private static void Commit(string path, XmlDocument document, Action<string> publish)
        {
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    document.Save(stream);
                    stream.Flush(true);
                }
                RequireValid(ReadFile(temporary));
                publish(temporary);
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (IsSettingsError(ex))
                {
                    Console.WriteLine("Could not remove the settings temporary file: " + ex.Message);
                }
            }
        }

        private sealed class ReadResult
        {
            internal XmlDocument Document;
            internal Exception Error;
            internal bool Exists => Document != null || Error != null;
        }

        private static ReadResult ReadFile(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > MaxFileSize)
                        throw new InvalidDataException("The settings file exceeds 4 MiB.");
                    // Check depth before building a DOM or deserializing anything.
                    using (var reader = XmlReader.Create(stream, ReaderSettings(MaxFileSize)))
                        CheckDepth(reader);
                    stream.Position = 0;
                    var document = new XmlDocument { XmlResolver = null };
                    using (var reader = XmlReader.Create(stream, ReaderSettings(MaxFileSize)))
                        document.Load(reader);
                    ValidateDocument(document);
                    return new ReadResult { Document = document };
                }
            }
            catch (FileNotFoundException) { return new ReadResult(); }
            catch (Exception ex) when (IsSettingsError(ex)) { return new ReadResult { Error = ex }; }
        }

        private static XmlDocument RequireValid(ReadResult result)
        {
            if (result.Document == null)
                throw new InvalidDataException(result.Error?.Message ?? "The settings file was not found.", result.Error);
            return result.Document;
        }

        internal static bool IsSettingsError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is XmlException ||
                   ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException ||
                   ex is FormatException || ex is OverflowException || ex is NotSupportedException ||
                   ex is System.Security.SecurityException;
        }

        private static XmlReaderSettings ReaderSettings(int maxCharacters)
        {
            return new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = maxCharacters
            };
        }

        private static void CheckDepth(XmlReader reader)
        {
            while (reader.Read())
                if (reader.Depth > MaxXmlDepth)
                    throw new InvalidDataException("The settings XML is nested too deeply.");
        }

        private static void ValidateDocument(XmlDocument document)
        {
            var root = document.DocumentElement;
            if (root == null || root.Name != "settings")
                throw new InvalidDataException("Expected a Switcheroo <settings> document.");
            foreach (var section in Containers(root))
            {
                if (section.Name == "globalSettings")
                    ValidateScope(section);
                else if (section.Name == "localSettings")
                    foreach (var profile in Containers(section))
                        ValidateScope(profile);
                else
                    throw new InvalidDataException("Unknown settings section: " + section.Name + ".");
            }
        }

        private static IEnumerable<XmlElement> Containers(XmlElement parent)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (parent.HasAttributes)
                throw new InvalidDataException("Unexpected attributes on " + parent.Name + ".");
            foreach (XmlNode child in parent.ChildNodes)
            {
                var element = child as XmlElement;
                if (element != null && element.NamespaceURI.Length == 0 && names.Add(element.Name))
                    yield return element;
                else if (child.NodeType != XmlNodeType.Whitespace && child.NodeType != XmlNodeType.Comment)
                    throw new InvalidDataException("Unexpected or duplicate content in " + parent.Name + ".");
            }
        }

        private static void ValidateScope(XmlElement scope)
        {
            if (scope.HasAttributes)
                throw new InvalidDataException("Unexpected attributes on " + scope.Name + ".");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlNode child in scope.ChildNodes)
            {
                if (child.NodeType == XmlNodeType.Whitespace || child.NodeType == XmlNodeType.Comment)
                    continue;
                var setting = child as XmlElement;
                if (setting == null || setting.Name != "setting" || setting.NamespaceURI.Length != 0 ||
                    setting.Attributes.Count != 1 || !setting.HasAttribute("name") ||
                    string.IsNullOrWhiteSpace(setting.GetAttribute("name")) ||
                    !names.Add(setting.GetAttribute("name")) ||
                    setting.ChildNodes.Cast<XmlNode>().Any(node =>
                        node.NodeType != XmlNodeType.Text && node.NodeType != XmlNodeType.CDATA &&
                        node.NodeType != XmlNodeType.Whitespace && node.NodeType != XmlNodeType.SignificantWhitespace))
                    throw new InvalidDataException("Unexpected or duplicate setting in " + scope.Name + ".");
                var property = Settings.Default.Properties[setting.GetAttribute("name")];
                if (property != null)
                    ValidateValue(property, setting.InnerText);
            }
        }

        internal static void ValidateValue(SettingsProperty property, string text)
        {
            try
            {
                if (property.PropertyType == typeof(StringCollection))
                {
                    var values = (StringCollection)DeserializeEmbedded(text, PinSerializer);
                    if (property.Name == nameof(Settings.AppShortcutProcesses))
                    {
                        if (!AppShortcuts.IsValid(values))
                            throw new InvalidDataException("Expected at most ten shortcuts with no duplicate apps.");
                    }
                    else if (values == null || values.Cast<string>().Any(value => value == null))
                        throw new InvalidDataException("Invalid pinned processes.");
                }
                else if (property.Name == nameof(Settings.HighlightRules))
                {
                    if (text.Length > 0)
                    {
                        var rules = (List<HighlightRule>)DeserializeEmbedded(text, HighlightSerializer);
                        if (rules == null || rules.Any(rule => rule == null))
                            throw new InvalidDataException("Invalid highlight rules.");
                    }
                }
                else
                {
                    var value = TypeDescriptor.GetConverter(property.PropertyType).ConvertFromInvariantString(text);
                    if (value is double && (double.IsNaN((double)value) || double.IsInfinity((double)value)))
                        throw new InvalidDataException("Expected a finite number.");
                    if (property.Name == nameof(Settings.HotKey) && ((int)value < 0 || (int)value > 254))
                        throw new InvalidDataException("Invalid shortcut key code.");
                }
            }
            catch (Exception ex) when (IsSettingsError(ex))
            {
                throw new InvalidDataException("Invalid value for " + property.Name + ": " + ex.Message, ex);
            }
        }

        private static object DeserializeEmbedded(string text, XmlSerializer serializer)
        {
            using (var reader = XmlReader.Create(new StringReader(text), ReaderSettings(MaxEmbeddedSize)))
                CheckDepth(reader);
            using (var reader = XmlReader.Create(new StringReader(text), ReaderSettings(MaxEmbeddedSize)))
            {
                var result = serializer.Deserialize(reader, new XmlDeserializationEvents
                {
                    OnUnknownNode = (sender, args) => { throw new InvalidDataException("Unexpected node in embedded settings XML."); }
                });
                while (reader.Read()) { }
                return result;
            }
        }

        private XmlElement GetScope(XmlDocument document, SettingsProperty property, bool create)
        {
            var global = property.Attributes.Values.Cast<object>().Any(attribute => attribute is SettingsManageabilityAttribute);
            var name = global ? "globalSettings" : "localSettings";
            var section = Child(document.DocumentElement, name);
            if (section == null && create)
                section = Append(document.DocumentElement, name);
            if (global)
                return section;
            return Child(section, _machine) ?? (create ? Append(section, _machine) : null);
        }

        private void SetValue(XmlDocument document, SettingsProperty property, string text)
        {
            var scope = GetScope(document, property, true);
            var setting = FindSetting(scope, property.Name);
            if (setting == null)
            {
                setting = Append(scope, "setting");
                setting.SetAttribute("name", property.Name);
            }
            setting.InnerText = text;
        }

        private static IEnumerable<XmlElement> Elements(XmlElement parent)
        {
            return parent == null ? Enumerable.Empty<XmlElement>() : parent.ChildNodes.OfType<XmlElement>();
        }

        private static XmlElement Child(XmlElement parent, string name)
        {
            return Elements(parent).FirstOrDefault(node => node.Name == name);
        }

        private static XmlElement FindSetting(XmlElement scope, string name)
        {
            return Elements(scope).FirstOrDefault(node => node.GetAttribute("name").Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        private static XmlElement Append(XmlElement parent, string name)
        {
            return (XmlElement)parent.AppendChild(parent.OwnerDocument.CreateElement(name));
        }

        private static XmlDocument BlankDocument()
        {
            var document = new XmlDocument { XmlResolver = null };
            document.AppendChild(document.CreateXmlDeclaration("1.0", "utf-8", null));
            document.AppendChild(document.CreateElement("settings"));
            return document;
        }
    }
}
