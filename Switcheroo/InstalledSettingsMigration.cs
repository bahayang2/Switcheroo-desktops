using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Switcheroo.Properties;

namespace Switcheroo
{
    internal static class InstalledSettingsMigration
    {
        private const string SectionName = "Switcheroo.Properties.Settings";
        private const string SectionPath = "userSettings/" + SectionName;
        private const string ConfigAssembly = ", System.Configuration.ConfigurationManager";
        private const int MaxConfigSize = 4 * 1024 * 1024;
        private static readonly string[] LegacyVersions = { "9.3.1.9", "0.0.0.0" };

        internal static void TryMigrate(string executablePath)
        {
            try
            {
                var localRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var roamingRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!Path.IsPathFullyQualified(localRoot) || !Path.IsPathFullyQualified(roamingRoot))
                    return;
                if (!string.Equals(Path.GetFileName(executablePath), "switcheroo.exe", StringComparison.OrdinalIgnoreCase))
                    return;

                var exeConfig = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None).FilePath;
                var localConfig = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
                var roamingConfig = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoaming).FilePath;
                if (Migrate(executablePath, localRoot, roamingRoot, exeConfig, localConfig, roamingConfig,
                    Settings.Default.Properties))
                    Settings.Default.Reload();
            }
            catch (Exception ex) when (ex is ConfigurationErrorsException || PortableSettingsProvider.IsSettingsError(ex))
            {
                // The original profile remains untouched; on failure use the normal installed provider.
                Trace.TraceWarning("Could not migrate legacy Switcheroo settings: {0}", ex.Message);
            }
        }

        internal static bool Migrate(string executablePath, string localRoot, string roamingRoot,
            string exeConfig, string localConfig, string roamingConfig, SettingsPropertyCollection properties)
        {
            if (Exists(localConfig) || Exists(roamingConfig))
                return false;

            var values = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var version in LegacyVersions)
            {
                var relative = GetLegacyConfigPath(executablePath, version);
                if (relative == null)
                    return false;
                ReadValues(roamingRoot, relative, properties, values);
                ReadValues(localRoot, relative, properties, values);
                if (values.Count != 0)
                    break;
            }
            if (values.Count == 0)
                return false;

            // This is a completed upgrade, not a fresh profile for Settings.Upgrade to replace.
            values[nameof(Settings.FirstRun)] = new XElement("setting", new XAttribute("name", nameof(Settings.FirstRun)),
                new XAttribute("serializeAs", "String"), new XElement("value", "False"));
            var output = new XDocument(new XElement("configuration",
                new XElement("configSections",
                    new XElement("sectionGroup", new XAttribute("name", "userSettings"),
                        new XAttribute("type", "System.Configuration.UserSettingsGroup" + ConfigAssembly),
                        new XElement("section", new XAttribute("name", SectionName),
                            new XAttribute("type", "System.Configuration.ClientSettingsSection" + ConfigAssembly),
                            new XAttribute("allowExeDefinition", "MachineToLocalUser"),
                            new XAttribute("requirePermission", false)))),
                new XElement("userSettings", new XElement(SectionName, values.Values))));

            Directory.CreateDirectory(Path.GetDirectoryName(localConfig));
            var temp = localConfig + ".migration-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Save(stream);
                    stream.Flush(true);
                }

                var mapped = ConfigurationManager.OpenMappedExeConfiguration(new ExeConfigurationFileMap
                {
                    ExeConfigFilename = exeConfig,
                    RoamingUserConfigFilename = roamingConfig,
                    LocalUserConfigFilename = temp
                }, ConfigurationUserLevel.PerUserRoamingAndLocal);
                if (mapped.GetSection(SectionPath) is not ClientSettingsSection section ||
                    values.Keys.Any(name => section.Settings.Get(name)?.Value.ValueXml == null))
                    throw new InvalidDataException("The migrated settings could not be read by .NET.");

                if (Exists(roamingConfig))
                    return false;
                File.Move(temp, localConfig); // Same directory and no overwrite, including a concurrent migration.
                return true;
            }
            finally
            {
                File.Delete(temp);
            }
        }

        internal static string GetLegacyConfigPath(string executablePath, string version)
        {
            // This legacy build is unsigned. For a local executable, Framework URL evidence is
            // file:/// followed by the literal Windows path, not the escaped CodeBase URI.
            if (executablePath.Length < 3 || !char.IsAsciiLetter(executablePath[0]) ||
                executablePath[1] != ':' || executablePath[2] != '\\')
                return null;

            // ClientConfigPaths hashes a serialized root string. Reproduce just this NRBF record;
            // no BinaryFormatter, no deserialization, and SHA-1 is only for legacy path compatibility.
            using var bytes = new MemoryStream();
            using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write((byte)0); // SerializedStreamHeader
                writer.Write(1);       // root ID
                writer.Write(-1);      // header ID
                writer.Write(1);       // major version
                writer.Write(0);       // minor version
                writer.Write((byte)6); // BinaryObjectString
                writer.Write(1);       // object ID
                writer.Write(("file:///" + executablePath).ToUpperInvariant());
                writer.Write((byte)11); // MessageEnd
            }
            var hash = SHA1.HashData(bytes.ToArray());
            const string alphabet = "abcdefghijklmnopqrstuvwxyz012345";
            var suffix = new StringBuilder(32);
            for (var i = 0; i < hash.Length; i += 5)
            {
                for (var j = 0; j < 5; j++)
                    suffix.Append(alphabet[hash[i + j] & 31]);
                suffix.Append(alphabet[(hash[i] >> 5) | ((hash[i + 3] & 0x60) >> 2)]);
                suffix.Append(alphabet[(hash[i + 1] >> 5) | ((hash[i + 4] & 0x60) >> 2)]);
                suffix.Append(alphabet[(hash[i + 2] >> 5) | ((hash[i + 3] & 0x80) >> 4) | ((hash[i + 4] & 0x80) >> 3)]);
            }
            return Path.Combine("Switcheroo", Path.GetFileName(executablePath) + "_Url_" + suffix, version, "user.config");
        }

        private static bool Exists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static void ReadValues(string root, string relative, SettingsPropertyCollection properties,
            Dictionary<string, XElement> values)
        {
            var path = root;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                path = Path.Combine(path, part);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(path); }
                catch (FileNotFoundException) { return; }
                catch (DirectoryNotFoundException) { return; }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("The legacy settings path contains a symbolic link or junction.");
            }

            using var file = File.OpenRead(path);
            if (file.Length > MaxConfigSize)
                throw new InvalidDataException("The legacy settings file exceeds 4 MiB.");
            using var reader = XmlReader.Create(file, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxConfigSize
            });
            var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            if (document.Root?.Name != "configuration")
                throw new InvalidDataException("Expected a Framework configuration file.");
            var group = document.Root.Elements("userSettings").SingleOrDefault();
            var section = group?.Elements(SectionName).SingleOrDefault();
            if (section == null)
                return;
            if (group.HasAttributes || section.HasAttributes)
                throw new InvalidDataException("The legacy settings must be inline.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var setting in section.Elements("setting"))
            {
                var name = (string)setting.Attribute("name");
                var property = name == null ? null : properties[name];
                if (property == null || property.Name != name ||
                    property.Attributes[typeof(UserScopedSettingAttribute)] == null)
                    continue;
                var value = setting.Elements("value").SingleOrDefault();
                var serializeAs = property.SerializeAs == SettingsSerializeAs.Xml ? "Xml" : "String";
                if (!seen.Add(name) || (string)setting.Attribute("serializeAs") != serializeAs ||
                    setting.Attributes().Count() != 2 || setting.Elements().Count() != 1 ||
                    value == null || value.HasAttributes)
                    throw new InvalidDataException("Unexpected legacy setting format for " + name + ".");

                string text;
                if (serializeAs == "Xml")
                {
                    var payload = value.Elements().Single();
                    if (value.Nodes().OfType<XText>().Any(node => !string.IsNullOrWhiteSpace(node.Value)))
                        throw new InvalidDataException("Unexpected text next to XML for " + name + ".");
                    text = payload.ToString(SaveOptions.DisableFormatting);
                }
                else
                {
                    if (value.HasElements)
                        throw new InvalidDataException("Expected a string for " + name + ".");
                    text = value.Value;
                }
                PortableSettingsProvider.ValidateValue(property, text);
                values[name] = new XElement(setting);
            }
        }
    }
}
