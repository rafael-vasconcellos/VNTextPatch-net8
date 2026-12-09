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

        // Words that can never be an operand of '+', so a concatenation
        // never starts at them (e.g. "return" in: return a + "text").
        private static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "break", "case", "catch", "class", "const", "continue", "default", "delete",
            "do", "else", "enum", "extends", "finally", "for", "function", "getter", "goto",
            "if", "in", "incontextof", "instanceof", "int", "invalidate", "isvalid", "new",
            "octet", "property", "real", "return", "setter", "static", "string", "switch",
            "synchronized", "throw", "try", "typeof", "var", "while", "with"
        };

        private enum TokenKind
        {
            Word,
            Keyword,
            String,
            Punct
        }

        private readonly struct Token
        {
            public Token(TokenKind kind, int start, int end, char punct = '\0')
            {
                Kind = kind;
                Start = start;
                End = end;
                Punct = punct;
            }

            public TokenKind Kind { get; }
            public int Start { get; }
            public int End { get; }   // exclusive
            public char Punct { get; }

            // True for a single-character punctuator. Two-character operators
            // such as '++' or '+=' are never reported as '+'.
            public bool IsPunct(char c) => Kind == TokenKind.Punct && Punct == c && End - Start == 1;
        }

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
            List<Token> tokens = Tokenize(script);

            int index = 0;
            while (index < tokens.Count)
            {
                int end = ParseConcatenation(script, tokens, index, out int operandCount, out bool hasJapanese);
                if (!hasJapanese)
                {
                    index++;
                    continue;
                }

                if (operandCount == 1)
                {
                    // A lone literal is extracted without its quotes. Scanning resumes
                    // right after it, since a postfix such as .sprintf(...) may hold
                    // more literals.
                    Token literal = tokens[index];
                    yield return new Range(
                        literal.Start + 1,
                        literal.End - literal.Start - 2,
                        ScriptStringType.Message);

                    index++;
                }
                else
                {
                    // A concatenation (a + "b" + c, or the implicit "a" "b") is extracted
                    // as a whole expression so it can be translated as one unit.
                    int start = tokens[index].Start;
                    yield return new Range(
                        start,
                        tokens[end - 1].End - start,
                        ScriptStringType.Message);

                    index = end;
                }
            }
        }

        private static List<Token> Tokenize(string script)
        {
            List<Token> tokens = new List<Token>();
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

                // TJS2 string literals can use either quote style. The token
                // includes the quotes.
                if (current == '"' || current == '\'')
                {
                    char quote = current;
                    int literalStart = position++;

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
                            position++;
                            tokens.Add(new Token(TokenKind.String, literalStart, position));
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

                if (char.IsWhiteSpace(current))
                {
                    position++;
                    continue;
                }

                if (IsWordChar(current))
                {
                    int wordStart = position;
                    while (position < script.Length && IsWordChar(script[position]))
                        position++;

                    string word = script.Substring(wordStart, position - wordStart);
                    tokens.Add(new Token(
                        Keywords.Contains(word) ? TokenKind.Keyword : TokenKind.Word,
                        wordStart,
                        position));

                    continue;
                }

                // Compound operators ('++', '+=', '*=', ...) become one two-character
                // token, so they are not mistaken for the binary '+', '*', etc.
                bool compound = position + 1 < script.Length &&
                                ((current == '+' && (script[position + 1] == '+' || script[position + 1] == '=')) ||
                                 ("-*/%\\".IndexOf(current) >= 0 && script[position + 1] == '='));
                int length = compound ? 2 : 1;

                tokens.Add(new Token(TokenKind.Punct, position, position + length, current));
                position += length;
            }

            return tokens;
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == '$';
        }

        /// <summary>
        /// Parses operands joined by the binary '+' operator, or by sitting next to
        /// each other when both are string literals (TJS joins those implicitly).
        /// Returns the index of the token after the chain. <paramref name="hasJapanese"/>
        /// is true when at least one operand starts with a Japanese string literal.
        /// </summary>
        private static int ParseConcatenation(
            string script, List<Token> tokens, int start, out int operandCount, out bool hasJapanese)
        {
            operandCount = 0;
            hasJapanese = false;

            int end = ParseOperand(tokens, start);
            if (end < 0)
                return start;

            operandCount = 1;
            hasJapanese = StartsWithJapaneseLiteral(script, tokens[start]);

            while (end < tokens.Count)
            {
                int operandStart;
                if (tokens[end].IsPunct('+'))
                    operandStart = end + 1;
                else if (tokens[end].Kind == TokenKind.String && tokens[end - 1].Kind == TokenKind.String)
                    operandStart = end;
                else
                    break;

                int operandEnd = ParseOperand(tokens, operandStart);
                if (operandEnd < 0)
                    break;

                operandCount++;
                hasJapanese |= StartsWithJapaneseLiteral(script, tokens[operandStart]);
                end = operandEnd;
            }

            return end;
        }

        private static bool StartsWithJapaneseLiteral(string script, Token token)
        {
            return token.Kind == TokenKind.String &&
                   StringUtil.ContainsJapaneseText(script.Substring(token.Start + 1, token.End - token.Start - 2));
        }

        // operand := primary (('*' | '/' | '%' | '\') primary)*
        private static int ParseOperand(List<Token> tokens, int index)
        {
            int end = ParsePrimary(tokens, index);
            while (end >= 0 && end < tokens.Count && IsMultiplicativeOperator(tokens[end]))
            {
                int next = ParsePrimary(tokens, end + 1);
                if (next < 0)
                    break;

                end = next;
            }

            return end;
        }

        private static bool IsMultiplicativeOperator(Token token)
        {
            return token.IsPunct('*') || token.IsPunct('/') || token.IsPunct('%') || token.IsPunct('\\');
        }

        // primary := (literal | word | '(' ... ')' | '[' ... ']' | '%[' ... ']')
        //            ( '(' ... ')' | '[' ... ']' | '.' word )*
        private static int ParsePrimary(List<Token> tokens, int index)
        {
            if (index >= tokens.Count)
                return -1;

            Token token = tokens[index];
            int end;
            if (token.Kind == TokenKind.String || token.Kind == TokenKind.Word)
                end = index + 1;
            else if (token.IsPunct('(') || token.IsPunct('['))
                end = SkipBrackets(tokens, index);
            else if (token.IsPunct('%') && index + 1 < tokens.Count && tokens[index + 1].IsPunct('['))
                end = SkipBrackets(tokens, index + 1);
            else
                return -1;

            if (end < 0)
                return -1;

            while (end < tokens.Count)
            {
                Token next = tokens[end];
                if (next.IsPunct('(') || next.IsPunct('['))
                {
                    int close = SkipBrackets(tokens, end);
                    if (close < 0)
                        break;

                    end = close;
                }
                else if (next.IsPunct('.') && end + 1 < tokens.Count && tokens[end + 1].Kind == TokenKind.Word)
                {
                    end += 2;
                }
                else
                {
                    break;
                }
            }

            return end;
        }

        // Returns the index after the bracket that closes the one at 'index', or -1.
        private static int SkipBrackets(List<Token> tokens, int index)
        {
            int depth = 0;
            for (int i = index; i < tokens.Count; i++)
            {
                if (tokens[i].Kind != TokenKind.Punct)
                    continue;

                char c = tokens[i].Punct;
                if (c == '(' || c == '[' || c == '{')
                {
                    depth++;
                }
                else if ((c == ')' || c == ']' || c == '}') && --depth == 0)
                {
                    return i + 1;
                }
            }

            return -1;
        }
    }
}