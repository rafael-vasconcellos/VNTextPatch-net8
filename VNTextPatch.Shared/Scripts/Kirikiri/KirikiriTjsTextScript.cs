using System;
using System.Collections.Generic;
using System.Text;
using VNTextPatch.Shared.Util;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Reads and patches Japanese string literals in plain-text TJS2 source files.
    /// Compiled TJS bytecode is handled separately by <see cref="KirikiriTjsCompiledScript"/>.
    /// </summary>
    public sealed class KirikiriTjsTextScript : PlainTextScript
    {
        private Encoding _writeEncoding = StringUtil.SjisTunnelEncoding;

        public override string Extension => ".tjs";

        protected override Encoding GetReadEncoding(ArraySegment<byte> data)
        {
            // Check UTF-32 before UTF-16 because the UTF-32 little-endian BOM
            // also begins with the UTF-16 little-endian BOM.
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

            // TJS source files without a BOM are treated as Shift-JIS, matching
            // the default encoding used by the other Kirikiri text parsers.
            _writeEncoding = StringUtil.SjisTunnelEncoding;
            return StringUtil.SjisEncoding;
        }

        protected override Encoding GetWriteEncoding()
        {
            return _writeEncoding;
        }

        protected override IEnumerable<Range> GetRanges(string script)
        {
            int position = 0;

            while (position < script.Length)
            {
                char current = script[position];

                // Ignore line comments.
                if (current == '/' &&
                    position + 1 < script.Length &&
                    script[position + 1] == '/')
                {
                    position += 2;
                    while (position < script.Length &&
                           script[position] != '\r' &&
                           script[position] != '\n')
                    {
                        position++;
                    }

                    continue;
                }

                // Ignore block comments.
                if (current == '/' &&
                    position + 1 < script.Length &&
                    script[position + 1] == '*')
                {
                    position += 2;
                    while (position + 1 < script.Length &&
                           !(script[position] == '*' && script[position + 1] == '/'))
                    {
                        position++;
                    }

                    position = position + 1 < script.Length
                        ? position + 2
                        : script.Length;

                    continue;
                }

                // TJS2 string literals can use either quote style. The range
                // excludes the quotes so that the original delimiters remain
                // untouched when the file is patched.
                if (current == '"' || current == '\'')
                {
                    char quote = current;
                    int stringStart = ++position;

                    while (position < script.Length)
                    {
                        current = script[position];

                        // Skip escaped characters, including escaped line
                        // endings, so an escaped quote does not close the string.
                        if (current == '\\')
                        {
                            if (position + 1 >= script.Length)
                            {
                                position++;
                            }
                            else if (script[position + 1] == '\r' &&
                                     position + 2 < script.Length &&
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
                            int stringLength = position - stringStart;
                            if (stringLength > 0)
                            {
                                string value = script.Substring(stringStart, stringLength);

                                // Fragments of a concatenation ("a" + x + "b") are
                                // not translatable on their own, so skip them.
                                if (StringUtil.ContainsJapaneseText(value) &&
                                    !IsPartOfConcatenation(script, stringStart - 1, position))
                                {
                                    yield return new Range(
                                        stringStart,
                                        stringLength,
                                        ScriptStringType.Message);
                                }
                            }

                            position++;
                            break;
                        }

                        // An unescaped line ending terminates an invalid or
                        // incomplete single-line literal. Resume scanning at
                        // the line ending instead of consuming the rest of file.
                        if (current == '\r' || current == '\n')
                            break;

                        position++;
                    }

                    continue;
                }

                position++;
            }
        }

        /// <summary>
        /// Returns true when the string literal delimited by the quotes at
        /// <paramref name="openQuote"/> and <paramref name="closeQuote"/> is an
        /// operand of the binary '+' operator. '++' and '+=' are not counted.
        /// </summary>
        private static bool IsPartOfConcatenation(string script, int openQuote, int closeQuote)
        {
            // '+' right before the literal (whitespace and line breaks allowed).
            int before = openQuote - 1;
            while (before >= 0 && char.IsWhiteSpace(script[before]))
                before--;

            if (before >= 0 && script[before] == '+' &&
                !(before > 0 && script[before - 1] == '+'))
            {
                return true;
            }

            // '+' right after the literal, but not '+=' or '++'.
            int after = closeQuote + 1;
            while (after < script.Length && char.IsWhiteSpace(script[after]))
                after++;

            return after < script.Length && script[after] == '+' &&
                   !(after + 1 < script.Length &&
                     (script[after + 1] == '=' || script[after + 1] == '+'));
        }
    }
}