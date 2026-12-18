using System;
using System.IO;
using System.Threading;
using System.Xml;

namespace Switcheroo
{
    public sealed partial class PortableSettingsProvider
    {
        private static void Commit(string path, XmlDocument document, Action<string> publish)
        {
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                // Keep sync readers out until the staged bytes have passed validation.
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    document.Save(stream);
                    stream.Flush(true);
                    stream.Position = 0;
                    ReadDocument(stream);
                }

                // Windows must reopen the file for replacement. A reader can still win
                // that race. Only retry failures that leave the original names intact.
                const int sharingViolation = 32;
                const int unableToRemoveReplaced = 1175;
                for (int delay = 15; ; delay *= 2)
                {
                    try
                    {
                        publish(temporary);
                        return;
                    }
                    catch (IOException ex) when (delay <= 240 &&
                        (ex.HResult & 0xffff) is sharingViolation or unableToRemoveReplaced)
                    {
                        Thread.Sleep(delay);
                    }
                }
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
                    return new ReadResult { Document = ReadDocument(stream) };
            }
            catch (FileNotFoundException) { return new ReadResult(); }
            catch (Exception ex) when (IsSettingsError(ex)) { return new ReadResult { Error = ex }; }
        }

        private static XmlDocument ReadDocument(Stream stream)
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
            return document;
        }
    }
}
