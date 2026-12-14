using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using VNTextPatch.Shared;
using VNTextPatch.Shared.Scripts;
using VNTextPatch.Shared.Util;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Exports Japanese TJS string literals found in KAG auxiliary resources,
    /// such as [iscript] blocks and expression attributes, as labeled YAML data.
    /// </summary>
    public sealed class KirikiriKsAuxiliaryScript : StructuredScriptData
    {
        private readonly record struct Segment(int Offset, int Length);

        private static readonly Regex ExpressionAttributeRegex = new Regex(
            @"(?:^|\s)exp\s*=\s*(?:""(?<double>(?:\\.|[^""])*)""|'(?<single>(?:\\.|[^'])*)')",
            RegexOptions.Compiled);

        private Encoding _writeEncoding = StringUtil.SjisTunnelEncoding;
        private string? _script;
        private List<Segment> _segments = new List<Segment>();

        public override string TargetExtension => ".yaml";

        public override bool SupportsStructuredData => _script != null;

        public void Load(ScriptLocation location)
        {
            _script = null;
            _segments.Clear();

            byte[] bytes = File.ReadAllBytes(location.ToFilePath());
            ArraySegment<byte> data = KirikiriDescrambler.Descramble(new ArraySegment<byte>(bytes));

            Encoding encoding = GetReadEncoding(data);
            int preambleLength = encoding.GetPreamble().Length;
            byte[] buffer = data.Array ??
                throw new InvalidDataException("Kirikiri KS data has no underlying byte array.");

            string script = encoding.GetString(
                buffer,
                data.Offset + preambleLength,
                data.Count - preambleLength);
            List<Segment> segments = GetSegments(script).OrderBy(segment => segment.Offset).ToList();

            if (segments.Count == 0) return;
            _segments = segments;
            _script = script;
        }

        public override void ExportStructuredData(ScriptLocation destination)
        {
            string script = _script ??
                throw new InvalidOperationException("The KS file has not been loaded.");

            if (!IsYamlFile(destination))
                throw new NotSupportedException(YamlFolderRequired);

            if (_segments.Count == 0)
                return;

            List<YamlEntry> entries = _segments
                .Select(segment => new YamlEntry
                {
                    Label = YamlEntry.TextLabel,
                    Message = script.Substring(segment.Offset, segment.Length)
                })
                .ToList();

            string path = Path.Combine(destination.ToFolderPath(), "structured_ks.yaml");
            if(YamlScriptSerializer.UpdateLabeledScript(
                path, destination.ScriptNameWithoutExtension, entries, overwrite: false))
            {
                AppLogging.Default.LogInformation($"{destination.ScriptNameWithoutExtension}: {entries.Count} strings: structured metadata");
                return;
            }

            AppLogging.Default.LogInformation($"{destination.ScriptNameWithoutExtension}: structured metadata already exists; keeping it");
        }

        public override void ImportStructuredData(
            ScriptLocation source,
            ScriptLocation destination)
        {
            string script = _script ??
                throw new InvalidOperationException("The KS file has not been loaded.");

            if (!IsYamlFile(source))
                throw new NotSupportedException(YamlFolderRequired);

            List<YamlEntry>? entries = ReadLabeledScripts(source)
                .FirstOrDefault(item => string.Equals(
                    item.Key,
                    source.ScriptNameWithoutExtension,
                    StringComparison.Ordinal))
                .Value;

            if (entries == null)
            {
                if (_segments.Count == 0) return;
                AppLogging.Default.LogWarning(
                    $"{source.ScriptNameWithoutExtension}: no labeled entries were found in the YAML data.");
                return;
            }

            if (entries.Count != _segments.Count)
            {
                throw new InvalidDataException(
                    $"{source.ScriptName}: the YAML has {entries.Count} entries but the KS file has " +
                    $"{_segments.Count} strings. Entries cannot be added, removed or reordered.");
            }

            string newLine = script.Contains("\r\n") ? "\r\n" : "\n";
            StringBuilder patched = new StringBuilder(script.Length);
            int copied = 0;
            int updated = 0;

            for (int i = 0; i < _segments.Count; i++)
            {
                if (entries[i].Label != YamlEntry.UpdatedTextLabel)
                    continue;

                Segment segment = _segments[i];
                string text = (entries[i].Message ?? string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace("\n", newLine);

                ValidateReplacement(source.ScriptName, i + 1, segment, script, text);

                patched.Append(script, copied, segment.Offset - copied);
                patched.Append(text);
                copied = segment.Offset + segment.Length;
                updated++;
            }

            if (updated == 0)
                return;

            AppLogging.Default.LogInformation($"{destination.ScriptName}: {entries.Count} strings: structured metadata");
            patched.Append(script, copied, script.Length - copied);
            File.WriteAllText(destination.ToFilePath(), patched.ToString(), _writeEncoding);
        }

        private static IEnumerable<KeyValuePair<string, List<YamlEntry>>> ReadLabeledScripts(
            ScriptLocation source)
        {
            string structuredPath = Path.Combine(source.ToFolderPath(), "structured_ks.yaml");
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
                yield break;

            yield return new KeyValuePair<string, List<YamlEntry>>(
                source.ScriptNameWithoutExtension,
                YamlScriptSerializer.ReadLabeledScript(legacyPath));
        }

        private static IEnumerable<Segment> GetSegments(string script)
        {
            List<Segment> segments = new List<Segment>();
            bool inScript = false;
            int scriptBlockStart = -1;
            int lineStart = 0;

            while (lineStart < script.Length)
            {
                int lineEnd = lineStart;
                while (lineEnd < script.Length &&
                       script[lineEnd] != '\r' &&
                       script[lineEnd] != '\n')
                {
                    lineEnd++;
                }

                string line = script.Substring(lineStart, lineEnd - lineStart);
                string trimmed = line.TrimStart();

                int nextLine = lineEnd;
                if (nextLine < script.Length && script[nextLine] == '\r')
                    nextLine++;
                if (nextLine < script.Length && script[nextLine] == '\n')
                    nextLine++;

                if (trimmed == "[iscript]" || trimmed == "@iscript")
                {
                    inScript = true;
                    scriptBlockStart = nextLine;
                }
                else if (trimmed == "[endscript]" || trimmed == "@endscript")
                {
                    if (inScript && scriptBlockStart >= 0)
                    {
                        segments.AddRange(ScanTjsStrings(script, scriptBlockStart, lineStart));
                    }

                    inScript = false;
                    scriptBlockStart = -1;
                }
                else if (!inScript &&
                         trimmed.Length > 0 &&
                         !trimmed.StartsWith(";", StringComparison.Ordinal) &&
                         (trimmed.StartsWith("[", StringComparison.Ordinal) ||
                          trimmed.StartsWith("@", StringComparison.Ordinal)))
                {
                    foreach (Match match in ExpressionAttributeRegex.Matches(line))
                    {
                        Group value = match.Groups["double"].Success
                            ? match.Groups["double"]
                            : match.Groups["single"];

                        if (value.Success)
                        {
                            segments.AddRange(ScanTjsStrings(
                                script,
                                lineStart + value.Index,
                                lineStart + value.Index + value.Length));
                        }
                    }
                }

                lineStart = nextLine;
            }

            if (inScript && scriptBlockStart >= 0)
                segments.AddRange(ScanTjsStrings(script, scriptBlockStart, script.Length));

            return segments;
        }

        private static IEnumerable<Segment> ScanTjsStrings(
            string script,
            int start,
            int end)
        {
            int position = start;

            while (position < end)
            {
                char current = script[position];

                // Ignore TJS line comments.
                if (current == '/' &&
                    position + 1 < end &&
                    script[position + 1] == '/')
                {
                    position += 2;
                    while (position < end &&
                           script[position] != '\r' &&
                           script[position] != '\n')
                    {
                        position++;
                    }

                    continue;
                }

                // Ignore TJS block comments.
                if (current == '/' &&
                    position + 1 < end &&
                    script[position + 1] == '*')
                {
                    position += 2;
                    while (position + 1 < end &&
                           !(script[position] == '*' && script[position + 1] == '/'))
                    {
                        position++;
                    }

                    position = position + 1 < end ? position + 2 : end;
                    continue;
                }

                if (current != '"' && current != '\'')
                {
                    position++;
                    continue;
                }

                char quote = current;
                int literalStart = ++position;

                while (position < end)
                {
                    current = script[position];

                    if (current == '\\')
                    {
                        if (position + 1 >= end)
                        {
                            position++;
                        }
                        else if (script[position + 1] == '\r' &&
                                 position + 2 < end &&
                                 script[position + 2] == '\n')
                        {
                            position += 3;
                        }
                        else
                        {
                            position += 2;
                        }

                        continue;
                    }

                    if (current == quote)
                    {
                        int length = position - literalStart;
                        if (length > 0 &&
                            StringUtil.ContainsJapaneseText(script.Substring(literalStart, length)))
                        {
                            yield return new Segment(literalStart, length);
                        }

                        position++;
                        break;
                    }

                    if (current == '\r' || current == '\n')
                        break;

                    position++;
                }
            }
        }

        private static void ValidateReplacement(
            string scriptName,
            int entryNumber,
            Segment segment,
            string script,
            string text)
        {
            char quote = script[segment.Offset - 1];
            bool valid = !text.Contains("\r") &&
                         !text.Contains("\n") &&
                         !HasUnescapedQuote(text, quote) &&
                         !EndsWithUnescapedBackslash(text);

            if (!valid)
            {
                string preview = text.Length > 60 ? text.Substring(0, 60) + "..." : text;
                throw new InvalidDataException(
                    $"{scriptName}: entry {entryNumber} would break the TJS string literal " +
                    "(use an escaped quote or the other quote style): " +
                    preview.Replace("\r", "").Replace("\n", " "));
            }
        }

        private static bool HasUnescapedQuote(string text, char quote)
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

        private static bool EndsWithUnescapedBackslash(string text)
        {
            int trailingBackslashes = 0;
            for (int i = text.Length - 1; i >= 0 && text[i] == '\\'; i--)
                trailingBackslashes++;

            return trailingBackslashes % 2 != 0;
        }

        private Encoding GetReadEncoding(ArraySegment<byte> data)
        {
            if (data.Count >= 4 &&
                data[0] == 0xFF && data[1] == 0xFE &&
                data[2] == 0x00 && data[3] == 0x00)
            {
                _writeEncoding = new UTF32Encoding(bigEndian: false, byteOrderMark: true);
                return _writeEncoding;
            }

            if (data.Count >= 4 &&
                data[0] == 0x00 && data[1] == 0x00 &&
                data[2] == 0xFE && data[3] == 0xFF)
            {
                _writeEncoding = new UTF32Encoding(bigEndian: true, byteOrderMark: true);
                return _writeEncoding;
            }

            if (data.Count >= 3 &&
                data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            {
                _writeEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
                return _writeEncoding;
            }

            if (data.Count >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            {
                _writeEncoding = Encoding.Unicode;
                return _writeEncoding;
            }

            if (data.Count >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            {
                _writeEncoding = Encoding.BigEndianUnicode;
                return _writeEncoding;
            }

            _writeEncoding = StringUtil.SjisTunnelEncoding;
            return StringUtil.SjisEncoding;
        }

        private static bool IsYamlFile(ScriptLocation location)
        {
            return location.Collection is FolderScriptCollection &&
                   YamlScriptSerializer.HasYamlExtension(location.ToFilePath());
        }

        private const string YamlFolderRequired =
            "Kirikiri KS auxiliary resources are exported as structured YAML. " +
            "Use a folder as the text path together with --output=yaml.";
    }
}
