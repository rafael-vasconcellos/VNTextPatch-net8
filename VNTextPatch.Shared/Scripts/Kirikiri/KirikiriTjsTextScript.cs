using System;
using System.Text;
using Microsoft.Extensions.Logging;
using VNTextPatch.Shared.Util;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Exports the Japanese strings of a plain-text TJS2 source file as labeled
    /// entries and patches back only the ones the user marked as "updated_text".
    /// Compiled TJS bytecode is handled separately by <see cref="KirikiriTjsCompiledScript"/>.
    /// </summary>
    public sealed class KirikiriTjsTextScript : StructuredScriptData
    {
        public override string TargetExtension => ".yaml";

        // A lone string literal (extracted without its quotes) or a whole
        // concatenation expression (extracted with its quotes and code).
        private readonly record struct Segment(int Offset, int Length, bool IsLiteral);

        private Encoding _writeEncoding = StringUtil.SjisTunnelEncoding;
        private string? _script;
        private List<Segment> _segments = new List<Segment>();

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

        public override bool SupportsStructuredData => _script != null;

        public void Load(ScriptLocation location)
        {
            _script = null;
            _segments = new List<Segment>();

            byte[] data = File.ReadAllBytes(location.ToFilePath());
            Encoding encoding = GetReadEncoding(new ArraySegment<byte>(data));
            int preambleLength = encoding.GetPreamble().Length;
            string script = encoding.GetString(data, preambleLength, data.Length - preambleLength);

            _segments = GetSegments(script).ToList();
            _script = script;
        }

        /// <summary>
        /// Writes labeled entries to the shared structured_tjs.yaml file, keyed by script name.
        /// Edit the label to "updated_text" to have it inserted.
        /// </summary>
        public override void ExportStructuredData(ScriptLocation destination)
        {
            string script = _script ?? throw new InvalidOperationException("The TJS file has not been loaded.");

            if (!IsYamlFile(destination)) throw new NotSupportedException(YamlFolderRequired);

            // Nothing to translate: do not leave an empty file behind. The inserter
            // simply keeps the original script when there is no text file for it.
            if (_segments.Count == 0)
            {
                AppLogging.Default.LogInformation($"{destination.ScriptName}: no strings");
                return;
            }

            List<YamlEntry> entries = _segments
                .Select(s => new YamlEntry
                {
                    Label = YamlEntry.TextLabel,
                    Message = script.Substring(s.Offset, s.Length)
                })
                .ToList();

            var path = Path.Combine(destination.ToFolderPath(), "structured_tjs.yaml");
            if (YamlScriptSerializer.UpdateLabeledScript(path, destination.ScriptNameWithoutExtension, entries, false))
            {
                AppLogging.Default.LogInformation($"{destination.ScriptNameWithoutExtension}: {entries.Count} strings: structured metadata");
                return;
            }

            AppLogging.Default.LogInformation($"{destination.ScriptNameWithoutExtension}: structured metadata already exists; keeping it");
        }

        /// <summary>
        /// Replaces the strings labeled "updated_text" and leaves everything else
        /// untouched. Supports the shared structured_tjs.yaml format and legacy per-script files.
        /// </summary>
        public override void ImportStructuredData(ScriptLocation source, ScriptLocation destination)
        {
            string script = _script ?? throw new InvalidOperationException("The TJS file has not been loaded.");

            if (!IsYamlFile(source))
                throw new NotSupportedException(YamlFolderRequired);

            List<YamlEntry>? entries = ReadLabeledScripts(source)
                .FirstOrDefault(labeledScript =>
                    string.Equals(
                        labeledScript.Key,
                        source.ScriptNameWithoutExtension,
                        StringComparison.Ordinal))
                .Value;

            // Scripts without strings have no entry in either YAML layout.
            if (entries == null)
            {
                if (_segments.Count == 0) return;
                AppLogging.Default.LogWarning(
                    $"{source.ScriptNameWithoutExtension}: no labeled entries were found in the YAML data.");
                return;
            }

            if (entries.Count != _segments.Count)
                throw new InvalidDataException(
                    $"{source.ScriptName}: the YAML has {entries.Count} entries but the TJS file has " +
                    $"{_segments.Count} strings. Entries cannot be added, removed or reordered.");

            // Keep the line ending style of the original file inside replaced text.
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

            AppLogging.Default.LogInformation($"{source.ScriptName}: {updated}/{_segments.Count} strings inserted");
            if (updated == 0)
                return;

            AppLogging.Default.LogInformation($"{destination.ScriptName}: {entries.Count} strings: structured metadata");
            patched.Append(script, copied, script.Length - copied);
            File.WriteAllText(destination.ToFilePath(), patched.ToString(), _writeEncoding);
        }

        /// <summary>
        /// Reads labeled scripts from the shared structured_tjs.yaml file. If it does not
        /// exist, treats the source YAML file as the legacy single-script format.
        /// </summary>
        private static IEnumerable<KeyValuePair<string, List<YamlEntry>>> ReadLabeledScripts(
            ScriptLocation source)
        {
            string structuredPath = Path.Combine(source.ToFolderPath(), "structured_tjs.yaml");
            if (File.Exists(structuredPath))
            {
                foreach (KeyValuePair<string, List<YamlEntry>> labeledScript in
                         YamlScriptSerializer.ReadLabeledScripts(structuredPath))
                {
                    yield return labeledScript;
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

        // A replacement that changes the structure would silently produce a broken
        // script, so reject it and point at the entry instead.
        private static void ValidateReplacement(string scriptName, int entryNumber, Segment segment, string script, string text)
        {
            bool valid;
            if (segment.IsLiteral)
            {
                char quote = script[segment.Offset - 1];
                valid = !HasUnescapedQuote(text, quote);
            }
            else
            {
                List<Token> tokens = Tokenize(text);
                valid = tokens.Count > 0 &&
                        ParseConcatenation(text, tokens, 0, out _, out _) == tokens.Count;
            }

            if (!valid)
            {
                string preview = text.Length > 60 ? text.Substring(0, 60) + "..." : text;
                throw new InvalidDataException(
                    $"{scriptName}: entry {entryNumber} would break the TJS syntax " +
                    (segment.IsLiteral
                        ? "(unescaped quote inside the string; use \\\" or the other quote style): "
                        : "(it must remain a single '+' concatenation with balanced quotes and parentheses): ") +
                    preview.Replace("\r", "").Replace("\n", " "));
            }
        }

        private const string YamlFolderRequired =
            "Plain-text TJS files are exported as structured YAML. Use a folder as the " +
            "text path together with --output=yaml, e.g. `extractlocal <source> <folder> --output=yaml`.";

        private static bool IsYamlFile(ScriptLocation location)
        {
            return location.Collection is FolderScriptCollection &&
                   YamlScriptSerializer.HasYamlExtension(location.ToFilePath());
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

        private Encoding GetReadEncoding(ArraySegment<byte> data)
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

        private static IEnumerable<Segment> GetSegments(string script)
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
                    yield return new Segment(literal.Start + 1, literal.End - literal.Start - 2, true);

                    index++;
                }
                else
                {
                    // A concatenation (a + "b" + c, or the implicit "a" "b") is extracted
                    // as a whole expression so it can be translated as one unit.
                    int start = tokens[index].Start;
                    yield return new Segment(start, tokens[end - 1].End - start, false);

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
