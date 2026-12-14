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
    public sealed class KirikiriKsAuxiliaryScript : YamlStructuredScriptData
    {
        private readonly record struct Segment(int Offset, int Length);

        private static readonly Regex ExpressionAttributeRegex = new Regex(
            @"(?:^|\s)exp\s*=\s*(?:""(?<double>(?:\\.|[^""])*)""|'(?<single>(?:\\.|[^'])*)')",
            RegexOptions.Compiled);

        private List<Segment> _segments = new List<Segment>();

        protected override string StructuredFileName => "structured_ks.yaml";

        protected override int SegmentCount => _segments.Count;

        protected override (int Offset, int Length) GetSegment(int index)
        {
            Segment segment = _segments[index];
            return (segment.Offset, segment.Length);
        }

        public override void Load(ScriptLocation location)
        {
            Script = null;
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
            Script = script;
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

        protected override bool ValidateReplacement(
            string scriptName,
            int entryNumber,
            int segmentIndex,
            string text)
        {
            Segment segment = _segments[segmentIndex];
            char quote = Script![segment.Offset - 1];
            bool valid = !text.Contains("\r") &&
                         !text.Contains("\n") &&
                         !HasUnescapedQuote(text, quote) &&
                         !EndsWithUnescapedBackslash(text);

            if (!valid)
            {
                string preview = text.Length > 60 ? text.Substring(0, 60) + "..." : text;
                AppLogging.Default.LogError(
                    $"{scriptName}: entry {entryNumber} would break the TJS string literal " +
                    "(use an escaped quote or the other quote style): " +
                    preview.Replace("\r", "").Replace("\n", " "));
                return false;
            }

            return true;
        }

        private static bool EndsWithUnescapedBackslash(string text)
        {
            int trailingBackslashes = 0;
            for (int i = text.Length - 1; i >= 0 && text[i] == '\\'; i--)
                trailingBackslashes++;

            return trailingBackslashes % 2 != 0;
        }

    }
}
