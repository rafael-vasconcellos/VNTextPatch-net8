using System;
using System.Text;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using VNTextPatch.Shared.Util;

namespace VNTextPatch.Shared.Scripts
{
    /// <summary>
    /// Base class for scripts that export and import labeled YAML entries
    /// while preserving the original source file around translated segments.
    /// </summary>
    public abstract class YamlStructuredScriptData : StructuredScriptData
    {
        private const string YamlFolderRequired =
            "Kirikiri text resources are exported as structured YAML. " +
            "Use a folder as the text path together with --output=yaml.";

        protected Encoding WriteEncoding { get; set; } = StringUtil.SjisTunnelEncoding;

        protected string? Script { get; set; }

        public sealed override bool SupportsStructuredData => Script != null;

        public sealed override string TargetExtension => ".yaml";

        protected abstract string StructuredFileName { get; }

        protected abstract int SegmentCount { get; }

        protected abstract (int Offset, int Length) GetSegment(int index);

        public abstract void Load(ScriptLocation location);

        protected abstract bool ValidateReplacement(
            string scriptName,
            int entryNumber,
            int segmentIndex,
            string text);

        public sealed override void ExportStructuredData(ScriptLocation destination)
        {
            string script = Script ??
                throw new InvalidOperationException("The source file has not been loaded.");

            if (!IsYamlFile(destination))
                throw new NotSupportedException(YamlFolderRequired);

            if (SegmentCount == 0)
                return;

            List<YamlEntry> entries = Enumerable.Range(0, SegmentCount)
                .Select(index =>
                {
                    (int offset, int length) = GetSegment(index);
                    return new YamlEntry
                    {
                        Label = YamlEntry.TextLabel,
                        Message = script.Substring(offset, length)
                    };
                })
                .ToList();

            string path = Path.Combine(destination.ToFolderPath(), StructuredFileName);
            if (YamlScriptSerializer.UpdateLabeledScript(
                path, destination.ScriptNameWithoutExtension, entries, overwrite: false))
            {
                AppLogging.Default.LogInformation(
                    $"{destination.ScriptNameWithoutExtension}: {entries.Count} strings: structured metadata");
                return;
            }

            AppLogging.Default.LogInformation(
                $"{destination.ScriptNameWithoutExtension}: structured metadata already exists; keeping it");
        }

        public sealed override void ImportStructuredData(
            ScriptLocation source,
            ScriptLocation destination)
        {
            string script = Script ??
                throw new InvalidOperationException("The source file has not been loaded.");

            if (!IsYamlFile(source))
                throw new NotSupportedException(YamlFolderRequired);

            List<YamlEntry>? entries = ReadLabeledScripts(source)
                .FirstOrDefault(item => string.Equals(
                    item.Key,
                    source.ScriptNameWithoutExtension,
                    StringComparison.Ordinal))
                .Value;

            if (entries == null)
                return;

            if (entries.Count != SegmentCount)
            {
                throw new InvalidDataException(
                    $"{source.ScriptName}: the YAML has {entries.Count} entries but the source file has " +
                    $"{SegmentCount} strings. Entries cannot be added, removed or reordered.");
            }

            string newLine = script.Contains("\r\n") ? "\r\n" : "\n";
            StringBuilder patched = new StringBuilder(script.Length);
            int copied = 0;
            int updated = 0;

            for (int i = 0; i < SegmentCount; i++)
            {
                if (entries[i].Label != YamlEntry.UpdatedTextLabel)
                    continue;

                (int offset, int length) = GetSegment(i);
                string text = (entries[i].Message ?? string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace("\n", newLine);

                if (!ValidateReplacement(source.ScriptName, i + 1, i, text))
                    continue;

                patched.Append(script, copied, offset - copied);
                patched.Append(text);
                copied = offset + length;
                updated++;
            }

            AppLogging.Default.LogInformation(
                $"{source.ScriptName}: {updated}/{SegmentCount} strings inserted");

            if (updated == 0)
                return;

            patched.Append(script, copied, script.Length - copied);
            File.WriteAllText(destination.ToFilePath(), patched.ToString(), WriteEncoding);
        }

        /// <summary>
        /// Reads the shared YAML file, or falls back to the legacy per-script YAML file.
        /// The iterator keeps the same lazy, single-pass behavior for both formats.
        /// </summary>
        private IEnumerable<KeyValuePair<string, List<YamlEntry>>> ReadLabeledScripts(
            ScriptLocation source)
        {
            // The file next to the script wins; the one at the root is the fallback.
            string localPath = Path.Combine(source.ToFolderPath(), StructuredFileName);
            string rootPath = Path.Combine(source.ToRootFolderPath(), StructuredFileName);
            string structuredPath = File.Exists(localPath) ? localPath : rootPath;
            if (File.Exists(structuredPath))
            {
                foreach (KeyValuePair<string, List<YamlEntry>> item in
                         YamlScriptSerializer.ReadLabeledScripts(structuredPath))
                {
                    yield return item;
                }

                yield break;
            }

            string legacyPath = source.ToFilePath();
            if (!File.Exists(legacyPath))
            {
                AppLogging.Default.LogWarning($"{structuredPath} does not exist");
                yield break;
            }

            yield return new KeyValuePair<string, List<YamlEntry>>(
                source.ScriptNameWithoutExtension,
                YamlScriptSerializer.ReadLabeledScript(legacyPath));
        }

        protected Encoding GetReadEncoding(ArraySegment<byte> data)
        {
            // Check UTF-32 before UTF-16 because the UTF-32 little-endian BOM
            // also begins with the UTF-16 little-endian BOM.
            if (data.Count >= 4 &&
                data[0] == 0xFF && data[1] == 0xFE &&
                data[2] == 0x00 && data[3] == 0x00)
            {
                WriteEncoding = new UTF32Encoding(bigEndian: false, byteOrderMark: true);
                return WriteEncoding;
            }

            if (data.Count >= 4 &&
                data[0] == 0x00 && data[1] == 0x00 &&
                data[2] == 0xFE && data[3] == 0xFF)
            {
                WriteEncoding = new UTF32Encoding(bigEndian: true, byteOrderMark: true);
                return WriteEncoding;
            }

            if (data.Count >= 3 &&
                data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                WriteEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
                return WriteEncoding;
            }

            if (data.Count >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            {
                WriteEncoding = Encoding.Unicode;
                return WriteEncoding;
            }

            if (data.Count >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            {
                WriteEncoding = Encoding.BigEndianUnicode;
                return WriteEncoding;
            }

            WriteEncoding = StringUtil.SjisTunnelEncoding;
            return StringUtil.SjisEncoding;
        }

        protected static bool IsYamlFile(ScriptLocation location)
        {
            return location.Collection is FolderScriptCollection &&
                   YamlScriptSerializer.HasYamlExtension(location.ToFilePath());
        }

        protected static bool HasUnescapedQuote(string text, char quote)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\\')
                    i++;
                else if (text[i] == quote)
                    return true;
            }

            return false;
        }
    }
}
