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
            int significantPositionBeforePrevious = -1;
            int previousSignificantPosition = -1;
            int lastSignificantPosition = -1;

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
                            int literalEnd = position + 1;

                            if (stringLength > 0)
                            {
                                string value = script.Substring(stringStart, stringLength);
                                if (StringUtil.ContainsJapaneseText(value) &&
                                    !IsConcatenatedStringOperand(
                                        script,
                                        literalEnd,
                                        significantPositionBeforePrevious,
                                        previousSignificantPosition,
                                        lastSignificantPosition))
                                {
                                    yield return new Range(
                                        stringStart,
                                        stringLength,
                                        ScriptStringType.Message);
                                }
                            }

                            // Treat the complete literal as one significant token.
                            // Its contents must not affect operator detection.
                            significantPositionBeforePrevious = previousSignificantPosition;
                            previousSignificantPosition = lastSignificantPosition;
                            lastSignificantPosition = position;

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

                if (!char.IsWhiteSpace(current))
                {
                    significantPositionBeforePrevious = previousSignificantPosition;
                    previousSignificantPosition = lastSignificantPosition;
                    lastSignificantPosition = position;
                }

                position++;
            }
        }

        private static bool IsConcatenatedStringOperand(
            string script,
            int literalEnd,
            int significantPositionBeforePrevious,
            int previousSignificantPosition,
            int lastSignificantPosition)
        {
            int next = FindNextSignificantPosition(script, literalEnd);

            // A literal immediately following a binary '+' is one of its operands.
            // Do not treat it as concatenation when a higher-precedence operator
            // continues the literal expression (e.g. value + "text" * count).
            if (lastSignificantPosition >= 0 &&
                script[lastSignificantPosition] == '+' &&
                IsBinaryPlus(script, lastSignificantPosition, previousSignificantPosition) &&
                IsExpressionBoundaryAfterOperand(script, next))
            {
                return true;
            }

            // A literal immediately preceding a binary '+' is also an operand.
            // The prefix check avoids suppressing literals used by unary operators
            // or by a higher-precedence operation (e.g. -"text" + value).
            if (next >= 0 &&
                script[next] == '+' &&
                IsAdditionOperator(script, next) &&
                IsExpressionBoundaryBeforeOperand(
                    script,
                    lastSignificantPosition,
                    previousSignificantPosition))
            {
                return true;
            }

            // Also recognize a literal wrapped in a single pair of grouping
            // parentheses, e.g. value + ("text") or ("text") + value.
            if (lastSignificantPosition < 0 ||
                script[lastSignificantPosition] != '(' ||
                !IsGroupingParenthesis(script, previousSignificantPosition))
            {
                return false;
            }

            int closingParenthesis = next;
            if (closingParenthesis < 0 || script[closingParenthesis] != ')')
                return false;

            int afterParenthesis = FindNextSignificantPosition(script, closingParenthesis + 1);

            // The parenthesized literal is the left operand of '+'.
            if (afterParenthesis >= 0 &&
                script[afterParenthesis] == '+' &&
                IsBinaryPlus(script, afterParenthesis, closingParenthesis) &&
                IsExpressionBoundaryBeforeOperand(
                    script,
                    previousSignificantPosition,
                    significantPositionBeforePrevious))
            {
                return true;
            }

            // The parenthesized literal is the right operand of '+'.
            return previousSignificantPosition >= 0 &&
                   script[previousSignificantPosition] == '+' &&
                   IsBinaryPlus(
                       script,
                       previousSignificantPosition,
                       significantPositionBeforePrevious) &&
                   IsExpressionBoundaryAfterOperand(script, afterParenthesis);
        }

        private static bool IsBinaryPlus(
            string script,
            int operatorPosition,
            int previousSignificantPosition)
        {
            return IsAdditionOperator(script, operatorPosition) &&
                   IsExpressionEndingAt(script, previousSignificantPosition);
        }

        private static bool IsAdditionOperator(string script, int position)
        {
            return position >= 0 &&
                   position < script.Length &&
                   script[position] == '+' &&
                   (position + 1 >= script.Length ||
                    (script[position + 1] != '+' && script[position + 1] != '='));
        }

        private static bool IsExpressionEndingAt(string script, int position)
        {
            if (position < 0)
                return false;

            char current = script[position];

            if (IsIdentifierCharacter(current))
            {
                int identifierStart = position;
                while (identifierStart > 0 &&
                       IsIdentifierCharacter(script[identifierStart - 1]))
                {
                    identifierStart--;
                }

                string identifier = script.Substring(
                    identifierStart,
                    position - identifierStart + 1);

                return identifier is not (
                    "return" or "throw" or "case" or "else" or "do" or
                    "new" or "typeof" or "void" or "delete" or
                    "yield" or "await" or "in" or "instanceof" or
                    "var" or "const" or "let");
            }

            if (char.IsDigit(current) ||
                current == '"' || current == '\'' ||
                current == ')' || current == ']' || current == '}')
            {
                return true;
            }

            // Postfix increment/decrement also ends an expression. Requiring
            // adjacent characters avoids confusing "x + +value" with "x++".
            if ((current == '+' || current == '-') &&
                position > 0 &&
                script[position - 1] == current)
            {
                return IsExpressionEndingAt(script, position - 2);
            }

            return false;
        }

        private static bool IsExpressionBoundaryBeforeOperand(
            string script,
            int lastSignificantPosition,
            int previousSignificantPosition)
        {
            if (lastSignificantPosition < 0)
                return true;

            char previous = script[lastSignificantPosition];

            if (IsIdentifierCharacter(previous))
            {
                int identifierStart = lastSignificantPosition;
                while (identifierStart > 0 &&
                       IsIdentifierCharacter(script[identifierStart - 1]))
                {
                    identifierStart--;
                }

                string identifier = script.Substring(
                    identifierStart,
                    lastSignificantPosition - identifierStart + 1);

                return identifier is "return" or "throw" or "case" or "in" or "instanceof";
            }

            if (previous == '+')
            {
                return IsBinaryPlus(
                    script,
                    lastSignificantPosition,
                    previousSignificantPosition);
            }

            if (previous == '-' || previous == '*' || previous == '/' ||
                previous == '%' || previous == '.' || previous == '!' ||
                previous == '~' || previous == ')' || previous == ']' ||
                previous == '}' || previous == '"' || previous == '\'' ||
                char.IsDigit(previous))
            {
                return false;
            }

            return true;
        }

        private static bool IsExpressionBoundaryAfterOperand(
            string script,
            int nextSignificantPosition)
        {
            if (nextSignificantPosition < 0)
                return true;

            char next = script[nextSignificantPosition];

            // These operators continue the value as a higher-precedence or
            // postfix operand, rather than leaving the literal as a '+' operand.
            if (next == '.' || next == '[' || next == '(' ||
                next == '*' || next == '/' || next == '%')
            {
                return false;
            }

            if ((next == '+' || next == '-') &&
                nextSignificantPosition + 1 < script.Length &&
                script[nextSignificantPosition + 1] == next)
            {
                return false;
            }

            return true;
        }

        private static bool IsGroupingParenthesis(
            string script,
            int previousSignificantPosition)
        {
            if (previousSignificantPosition < 0)
                return true;

            char previous = script[previousSignificantPosition];

            if (IsIdentifierCharacter(previous))
            {
                int identifierStart = previousSignificantPosition;
                while (identifierStart > 0 &&
                       IsIdentifierCharacter(script[identifierStart - 1]))
                {
                    identifierStart--;
                }

                string identifier = script.Substring(
                    identifierStart,
                    previousSignificantPosition - identifierStart + 1);

                // Statement and binary-operator keywords can precede grouping.
                return identifier is "return" or "throw" or "case" or "in" or "instanceof";
            }

            // A parenthesis following an expression-ending token is a call,
            // not a grouping pair around the literal.
            return previous != ')' &&
                   previous != ']' &&
                   previous != '}' &&
                   previous != '"' &&
                   previous != '\'';
        }

        private static int FindNextSignificantPosition(string script, int position)
        {
            while (position < script.Length)
            {
                if (char.IsWhiteSpace(script[position]))
                {
                    position++;
                    continue;
                }

                if (script[position] == '/' && position + 1 < script.Length)
                {
                    if (script[position + 1] == '/')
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

                    if (script[position + 1] == '*')
                    {
                        int commentEnd = script.IndexOf(
                            "*/",
                            position + 2,
                            StringComparison.Ordinal);

                        if (commentEnd < 0)
                            return -1;

                        position = commentEnd + 2;
                        continue;
                    }
                }

                return position;
            }

            return -1;
        }

        private static bool IsIdentifierCharacter(char value)
        {
            return char.IsLetterOrDigit(value) || value == '_' || value == '$';
        }
    }
}
