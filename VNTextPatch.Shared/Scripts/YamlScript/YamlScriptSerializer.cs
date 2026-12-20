using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace VNTextPatch.Shared.Scripts
{
    /// <summary>
    /// Reads and writes VNTextPatch YAML script files in both dialogue
    /// (name/message) and labeled (text/updated_text) formats.
    /// </summary>
    internal static class YamlScriptSerializer
    {
        private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(false);

        private const string LabeledScriptHeader =
            "# VNTextPatch YAML script\n" +
            "#\n" +
            "# This file contains the text entries for one or more game scripts.\n" +
            "# Each root key identifies a script and maps to a list of text entries.\n" +
            "#\n" +
            "# Each entry must contain exactly one of the following fields:\n" +
            "#   text: Original text extracted from the game.\n" +
            "#   updated_text: Replacement text to use in the patched game.\n" +
            "#\n" +
            "# To translate an entry, rename its field from 'text' to 'updated_text'.\n" +
            "# Entries left as 'text' are not applied.\n" +
            "# Keep the script names and the order of entries unchanged.\n" +
            "#\n" +
            "# Lines beginning with '#' are comments and are ignored.\n" +
            "#\n";

        public static bool HasYamlExtension(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".yml", StringComparison.OrdinalIgnoreCase);
        }

        public static List<KeyValuePair<string, List<YamlEntry>>> ReadDialogueScripts(TextReader reader, string sourceName)
        {
            YamlStream yaml = LoadStream(reader, sourceName);
            List<KeyValuePair<string, List<YamlEntry>>> scripts = new List<KeyValuePair<string, List<YamlEntry>>>();
            if (yaml.Documents.Count == 0)
                return scripts;

            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
                throw Error(sourceName, yaml.Documents[0].RootNode, "The document root must be a mapping (script name -> list of dialogue entries).");

            foreach (KeyValuePair<YamlNode, YamlNode> script in root.Children)
            {
                string scriptName = ReadText(sourceName, script.Key);
                List<YamlEntry> entries = ReadEntries(
                    sourceName,
                    script.Value,
                    "The content of a script must be a list of dialogue entries.",
                    item => ReadDialogueEntry(sourceName, item));

                scripts.Add(new KeyValuePair<string, List<YamlEntry>>(scriptName, entries));
            }

            return scripts;
        }

        public static List<YamlEntry> ReadLabeledScript(string path)
        {
            using StreamReader reader = new StreamReader(path);
            return ReadLabeledScript(reader, Path.GetFileName(path));
        }

        public static List<YamlEntry> ReadLabeledScript(TextReader reader, string sourceName)
        {
            using IEnumerator<KeyValuePair<string, List<YamlEntry>>> scripts =
                ReadLabeledScripts(reader, sourceName).GetEnumerator();

            if (!scripts.MoveNext())
                throw new InvalidDataException(
                    $"{sourceName}: expected exactly one script name mapped to a list of 'text'/'updated_text' entries.");

            List<YamlEntry> entries = scripts.Current.Value;
            if (scripts.MoveNext())
                throw new InvalidDataException(
                    $"{sourceName}: expected exactly one script name mapped to a list of 'text'/'updated_text' entries.");

            return entries;
        }

        public static IEnumerable<KeyValuePair<string, List<YamlEntry>>> ReadLabeledScripts(string path)
        {
            using StreamReader reader = new StreamReader(path);
            foreach (KeyValuePair<string, List<YamlEntry>> script in
                     ReadLabeledScripts(reader, Path.GetFileName(path)))
            {
                yield return script;
            }
        }

        public static IEnumerable<KeyValuePair<string, List<YamlEntry>>> ReadLabeledScripts(TextReader reader, string sourceName)
        {
            YamlStream yaml = LoadStream(reader, sourceName);
            if (yaml.Documents.Count == 0)
                yield break;

            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
                throw Error(sourceName, yaml.Documents[0].RootNode,
                    "The document root must be a mapping (script name -> list of labeled entries).");

            foreach (KeyValuePair<YamlNode, YamlNode> script in root.Children)
            {
                string scriptName = ReadText(sourceName, script.Key);
                List<YamlEntry> entries = ReadEntries(
                    sourceName,
                    script.Value,
                    "the script content must be a list of entries.",
                    item => ReadLabeledEntry(sourceName, item));

                yield return new KeyValuePair<string, List<YamlEntry>>(scriptName, entries);
            }
        }

        public static string SerializeDialogueScripts(IEnumerable<KeyValuePair<string, List<YamlEntry>>> scripts)
        {
            YamlMappingNode root = BuildRootNode(
                scripts.Select(s => (s.Key, (IReadOnlyList<YamlEntry>)s.Value)),
                CreateDialogueEntryNode);
            return Emit(root);
        }

        // File format: the script name mapped to a list of single-field entries,
        // the same layout the YAML script format uses for one script per file.
        //
        //   scenario.yaml:
        //     - text: "..."
        //     - updated_text: "..."
        public static string SerializeLabeledScript(string scriptName, IReadOnlyList<YamlEntry> entries)
        {
            YamlMappingNode root = BuildRootNode(
                new[] { (scriptName, entries) },
                CreateLabeledEntryNode);
            return Emit(root);
        }

        public static void WriteLabeledScript(string path, string scriptName, IReadOnlyList<YamlEntry> entries)
        {
            WriteLabeledFile(path, SerializeLabeledScript(scriptName, entries));
        }

        public static bool UpdateLabeledScript(string path, string scriptName, IReadOnlyList<YamlEntry> entries, bool overwrite = true)
        {
            YamlStream yaml;
            if (File.Exists(path))
            {
                using StreamReader reader = new StreamReader(path);
                yaml = LoadStream(reader, Path.GetFileName(path));
            }
            else
            {
                yaml = new YamlStream();
            }

            if (yaml.Documents.Count == 0)
                yaml.Documents.Add(new YamlDocument(new YamlMappingNode()));

            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
            {
                throw Error(
                    Path.GetFileName(path),
                    yaml.Documents[0].RootNode,
                    "The document root must be a mapping (script name -> list of labeled entries).");
            }

            YamlSequenceNode sequence = new YamlSequenceNode();
            foreach (YamlEntry entry in entries)
                sequence.Add(CreateLabeledEntryNode(entry));

            YamlNode? existingKey = root.Children.Keys.FirstOrDefault(key =>
                key is YamlScalarNode scalar &&
                string.Equals(scalar.Value, scriptName, StringComparison.Ordinal));

            if (existingKey == null)
                root.Add(CreateNameNode(scriptName), sequence);
            else if (overwrite)
                root.Children[existingKey] = sequence;
            else return false;

            WriteLabeledFile(path, Emit(yaml));
            return true;
        }

        public static void WriteFile(string path, string yaml)
        {
            File.WriteAllText(path, yaml, Utf8WithoutBom);
        }

        private static void WriteLabeledFile(string path, string yaml)
        {
            WriteFile(path, LabeledScriptHeader + "\n" + yaml);
        }

        private static YamlStream LoadStream(TextReader reader, string sourceName)
        {
            YamlStream yaml = new YamlStream();
            try
            {
                yaml.Load(reader);
                return yaml;
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException($"{sourceName}: line {ex.Start.Line}: {ex.Message}", ex);
            }
        }

        private static List<YamlEntry> ReadEntries(
            string sourceName,
            YamlNode content,
            string invalidContentMessage,
            Func<YamlNode, YamlEntry> readEntry)
        {
            if (content is YamlScalarNode { Value: null or "" })
                return new List<YamlEntry>();

            if (content is not YamlSequenceNode sequence)
                throw Error(sourceName, content, invalidContentMessage);

            List<YamlEntry> entries = new List<YamlEntry>(sequence.Children.Count);
            foreach (YamlNode item in sequence.Children)
            {
                entries.Add(readEntry(item));
            }

            return entries;
        }

        private static YamlEntry ReadDialogueEntry(string sourceName, YamlNode node)
        {
            if (node is not YamlMappingNode map)
                throw Error(sourceName, node, "Each dialogue entry must be a mapping with 'name' and/or 'message'.");

            YamlEntry entry = new YamlEntry();
            foreach (KeyValuePair<YamlNode, YamlNode> field in map.Children)
            {
                string key = ReadText(sourceName, field.Key);
                switch (key)
                {
                    case "name":
                        entry.Name = ReadText(sourceName, field.Value);
                        break;

                    case "names":
                        if (field.Value is not YamlSequenceNode names)
                            throw Error(sourceName, field.Value, "'names' must be a list.");
                        entry.Names = new List<string>();
                        foreach (YamlNode name in names.Children)
                        {
                            entry.Names.Add(ReadText(sourceName, name));
                        }
                        break;

                    case "message":
                        entry.Message = ReadText(sourceName, field.Value);
                        break;

                    case "index":
                        break;

                    default:
                        throw Error(sourceName, field.Key, $"Unknown field '{key}'.");
                }
            }

            if (entry.Message == null)
                throw Error(sourceName, map, "The 'message' field is missing.");

            return entry;
        }

        private static YamlEntry ReadLabeledEntry(string sourceName, YamlNode node)
        {
            if (node is not YamlMappingNode map || map.Children.Count != 1)
                throw Error(sourceName, node, "each entry must have exactly one field: 'text' or 'updated_text'.");

            KeyValuePair<YamlNode, YamlNode> field = map.Children.First();
            string? label = (field.Key as YamlScalarNode)?.Value;
            if (label != YamlEntry.TextLabel && label != YamlEntry.UpdatedTextLabel)
                throw Error(sourceName, field.Key, $"unknown field '{label}'; use 'text' or 'updated_text'.");

            return new YamlEntry
            {
                Label = label,
                Message = ReadText(sourceName, field.Value)
            };
        }

        private static string ReadText(string sourceName, YamlNode node)
        {
            if (node is YamlScalarNode scalar)
                return scalar.Value ?? string.Empty;

            throw Error(sourceName, node, "Expected a string.");
        }

        private static InvalidDataException Error(string sourceName, YamlNode node, string message)
        {
            return new InvalidDataException($"{sourceName}: line {node.Start.Line}: {message}");
        }

        private static YamlMappingNode BuildRootNode(
            IEnumerable<(string ScriptName, IReadOnlyList<YamlEntry> Entries)> scripts,
            Func<YamlEntry, YamlMappingNode> createEntryNode)
        {
            YamlMappingNode root = new YamlMappingNode();
            foreach ((string scriptName, IReadOnlyList<YamlEntry> entries) in scripts)
            {
                YamlSequenceNode sequence = new YamlSequenceNode();
                foreach (YamlEntry entry in entries)
                {
                    sequence.Add(createEntryNode(entry));
                }

                root.Add(CreateNameNode(scriptName), sequence);
            }

            return root;
        }

        private static string Emit(YamlMappingNode root)
        {
            return Emit(new YamlStream(new YamlDocument(root)));
        }

        private static string Emit(YamlStream yaml)
        {
            StringWriter writer = new StringWriter();
            EmitterSettings settings = EmitterSettings.Default
                                                      .WithIndentedSequences()
                                                      .WithBestWidth(int.MaxValue)
                                                      .WithNewLine("\n");
            yaml.Save(new Emitter(writer, settings), false);
            return writer.ToString();
        }

        private static YamlMappingNode CreateDialogueEntryNode(YamlEntry entry)
        {
            YamlMappingNode node = new YamlMappingNode();

            // Quando há um nome de personagem, usa o estilo flow para manter
            // name e message na mesma linha: { name: Heitor, message: "Olá!" }.
            bool useFlowStyle = !string.IsNullOrEmpty(entry.Name) && entry.Names == null;

            if (entry.Names != null)
            {
                YamlSequenceNode names = new YamlSequenceNode();
                foreach (string name in entry.Names)
                {
                    names.Add(CreateNameNode(name));
                }
                node.Add("names", names);
            }
            else if (!string.IsNullOrEmpty(entry.Name))
            {
                node.Add("name", CreateNameNode(entry.Name));
            }

            // Escalares em bloco (|) não podem ser usados dentro de mapas flow.
            // Nesse caso, mensagens multilinha são serializadas com aspas e escapes.
            node.Add("message", CreateMessageNode(entry.Message ?? string.Empty, useFlowStyle));
            if (useFlowStyle) node.Style = MappingStyle.Flow;
            return node;
        }

        private static YamlMappingNode CreateLabeledEntryNode(YamlEntry entry)
        {
            if (string.IsNullOrEmpty(entry.Label))
                throw new InvalidOperationException("Labeled YAML entry is missing its label.");

            YamlMappingNode node = new YamlMappingNode();
            node.Add(entry.Label, CreateMessageNode(entry.Message ?? string.Empty, preferPlainStyle: true));
            return node;
        }

        private static YamlScalarNode CreateNameNode(string name)
        {
            // Sem aspas, como no template, a não ser que outro leitor de YAML pudesse
            // interpretar o texto como número, booleano ou nulo.
            return new YamlScalarNode(name)
            {
                Style = IsAmbiguousPlainScalar(name) ? ScalarStyle.DoubleQuoted : ScalarStyle.Any
            };
        }

        private static YamlScalarNode CreateMessageNode(
            string text,
            bool forceQuotedStyle = false,
            bool preferPlainStyle = false)
        {
            // Multi-line text is easier to review as a literal block; otherwise
            // labeled entries use plain style when safe and dialogue entries stay quoted.
            if (!forceQuotedStyle && CanUseLiteralStyle(text))
            {
                return new YamlScalarNode(text.Replace("\r\n", "\n"))
                {
                    Style = ScalarStyle.Literal
                };
            }

            if (!forceQuotedStyle && preferPlainStyle && CanUsePlainStyle(text))
            {
                return new YamlScalarNode(text)
                {
                    Style = ScalarStyle.Any
                };
            }

            return new YamlScalarNode(text)
            {
                Style = ScalarStyle.DoubleQuoted
            };
        }

        private static bool CanUsePlainStyle(string text)
        {
            if (IsAmbiguousPlainScalar(text))
                return false;

            foreach (char c in text)
            {
                if (c == '\r' || c == '\n' || c == '\t' || char.IsControl(c) || c == '\u2028' || c == '\u2029')
                    return false;
            }

            return true;
        }

        private static bool CanUseLiteralStyle(string text)
        {
            // Bloco literal (|) só para texto com várias linhas que o emitter consiga gravar sem perda.
            // Qualquer outro caso fica entre aspas duplas, que preserva o texto exatamente.
            if (!text.Contains('\n') || string.IsNullOrWhiteSpace(text) || char.IsWhiteSpace(text[0]))
                return false;

            // Terminar em 2+ quebras exigiria "|+", onde as linhas em branco depois do bloco fazem parte do valor.
            if (text.Replace("\r\n", "\n").EndsWith("\n\n", StringComparison.Ordinal))
                return false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))
                    return false;

                if (c != '\r' && c != '\n' && c != '\t' && (char.IsControl(c) || c == '\u2028' || c == '\u2029'))
                    return false;
            }

            return true;
        }

        private static bool IsAmbiguousPlainScalar(string text)
        {
            switch (text.ToLowerInvariant())
            {
                case "":
                case "~":
                case "null":
                case "true":
                case "false":
                case "yes":
                case "no":
                case "on":
                case "off":
                    return true;
            }

            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        }
    }

}
