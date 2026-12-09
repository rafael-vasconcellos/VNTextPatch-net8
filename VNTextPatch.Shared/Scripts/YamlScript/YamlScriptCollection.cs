using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Core.Events;


namespace VNTextPatch.Shared.Scripts
{
    public class YamlScriptCollection : IScriptDisposableCollection, IEmptyExtractionCleanup
    {
        private readonly Dictionary<string, List<YamlEntry>> _scripts = new Dictionary<string, List<YamlEntry>>();
        private readonly List<string> _scriptNames = new List<string>();
        private YamlScript _script;
        private bool _isDirty;
        private readonly bool _isFileBacked;

        public YamlScriptCollection(string filePath)
        {
            Name = filePath;
            _isFileBacked = true;

            if (File.Exists(filePath))
            {
                using (StreamReader reader = new StreamReader(filePath))
                {
                    Read(reader);
                }
            }

            _script = new YamlScript(this);
        }

        public YamlScriptCollection(TextReader reader, string name = "<memory>")
        {
            Name = name;
            _isFileBacked = false;

            Read(reader);
            _script = new YamlScript(this);
        }

        public static YamlScriptCollection? Load(string filePath)
        {
            if (File.Exists(filePath)) 
                return new YamlScriptCollection(filePath);
            return null;
        }

        public string Name
        {
            get;
        }

        public override string ToString()
        {
            return Name;
        }

        public IScript GetTemporaryScript()
        {
            return _script;
        }

        public IEnumerable<string> Scripts
        {
            get { return _scriptNames.ToArray(); }
        }

        public List<ScriptString> GetStrings(string scriptName)
        {
            var script = new YamlReadOnlyScript(new ScriptLocation(this, scriptName));
            return script.GetStrings().ToList();
        }

        public bool Exists(string scriptName)
        {
            return _scripts.ContainsKey(scriptName);
        }

        public void Add(string scriptName)
        {
            SetEntries(scriptName, new List<YamlEntry>());
        }

        public void Add(string scriptName, ScriptLocation copyFrom)
        {
            throw new NotImplementedException();
        }

        public void Dispose()
        {
            _script = null!;

            if (_isDirty && _isFileBacked)
            {
                Save();
                _isDirty = false;
            }
        }

        public void CleanupEmptyExtraction()
        {
            if (_isFileBacked)
                File.Delete(Name);
        }

        internal List<YamlEntry> GetEntries(string scriptName)
        {
            if (string.IsNullOrEmpty(scriptName))
                throw new Exception("Argument is empty.");
            if (!_scripts.ContainsKey(scriptName))
                throw new Exception($"Script '{scriptName}' was not found.");

            return _scripts[scriptName];
        }

        internal List<YamlEntry>? TryGetEntries(string scriptName)
        {
            try
            {
                return GetEntries(scriptName);
            } catch
            {
                return null;
            }
        }

        internal void SetEntries(string scriptName, List<YamlEntry> entries)
        {
            if (!_scripts.ContainsKey(scriptName))
                _scriptNames.Add(scriptName);

            _scripts[scriptName] = entries;
            _isDirty = true;
        }

        private void Read(TextReader reader)
        {
            YamlStream yaml = new YamlStream();
            try
            {
                yaml.Load(reader);
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException(Name + ": linha " + ex.Start.Line + ": " + ex.Message, ex);
            }

            if (yaml.Documents.Count == 0)
                return;

            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
                throw Error(yaml.Documents[0].RootNode, "The document root must be a mapping (script name -> list of dialogue entries).");

            foreach (KeyValuePair<YamlNode, YamlNode> script in root.Children)
            {
                string scriptName = ReadText(script.Key);
                List<YamlEntry> entries = new List<YamlEntry>();

                if (script.Value is YamlSequenceNode sequence)
                {
                    foreach (YamlNode item in sequence.Children)
                    {
                        entries.Add(ReadEntry(item));
                    }
                }
                else if (!(script.Value is YamlScalarNode { Value: null or "" }))
                {
                    throw Error(script.Value, "The content of a script must be a list of dialogue entries.");
                }

                _scriptNames.Add(scriptName);
                _scripts[scriptName] = entries;
            }
        }

        private YamlEntry ReadEntry(YamlNode node)
        {
            if (node is not YamlMappingNode map)
                throw Error(node, "Each dialogue entry must be a mapping with 'name' and/or 'message'.");

            YamlEntry entry = new YamlEntry();
            foreach (KeyValuePair<YamlNode, YamlNode> field in map.Children)
            {
                string key = ReadText(field.Key);
                switch (key)
                {
                    case "name":
                        entry.Name = ReadText(field.Value);
                        break;

                    case "names":
                        if (field.Value is not YamlSequenceNode names)
                            throw Error(field.Value, "'names' must be a list.");
                        entry.Names = new List<string>();
                        foreach (YamlNode name in names.Children)
                        {
                            entry.Names.Add(ReadText(name));
                        }
                        break;

                    case "message":
                        entry.Message = ReadText(field.Value);
                        break;
                    
                    case "index": break;

                    default:
                        throw Error(field.Key, "Unknown field '" + key + "'.");
                }
            }

            if (entry.Message == null) throw Error(map, "The 'message' field is missing.");

            return entry;
        }

        private string ReadText(YamlNode node)
        {
            if (node is YamlScalarNode scalar)
                return scalar.Value ?? string.Empty;

            throw Error(node, "Expected a string.");
        }

        private InvalidDataException Error(YamlNode node, string message)
        {
            return new InvalidDataException(Name + ": linha " + node.Start.Line + ": " + message);
        }

        public string GetYamlString()
        {
            YamlMappingNode root = new YamlMappingNode();
            foreach (string scriptName in _scriptNames)
            {
                YamlSequenceNode entries = new YamlSequenceNode();
                foreach (YamlEntry entry in _scripts[scriptName])
                {
                    entries.Add(CreateEntryNode(entry));
                }
                root.Add(CreateNameNode(scriptName), entries);
            }

            StringWriter yamlStringWriter = new StringWriter();
            EmitterSettings settings = EmitterSettings.Default
                                                      .WithIndentedSequences()
                                                      .WithBestWidth(int.MaxValue)
                                                      .WithNewLine("\n");
            new YamlStream(new YamlDocument(root))
                .Save(new Emitter(yamlStringWriter, settings), false);

            return yamlStringWriter.ToString();
        }

        public void Save()
        {
            string s = GetYamlString();
            //string tempPath = Name + ".temp";
            File.WriteAllText(
                Name,
                //InsertBlankLines(yamlStringWriter.ToString()), new UTF8Encoding(false)
                s, new UTF8Encoding(false)
            );
            //File.Move(tempPath, Name, true);
        }

        private static string InsertBlankLines(string yaml)
        {
            // O emitter não tem opção para isso, então é feito no texto. Seguro porque o conteúdo
            // das mensagens sempre fica indentado a partir da coluna 6: um "  - " na coluna 2 ou
            // um texto na coluna 0 só podem ser o início de uma fala ou de um script (ou o "...").
            StringBuilder result = new StringBuilder(yaml.Length + yaml.Length / 8);
            string? previousLine = null;
            foreach (string line in yaml.Split('\n'))
            {
                // YamlDocument.Save sempre grava o marcador de fim de documento; ele é opcional
                if (line == "...")
                    continue;

                if (previousLine != null && previousLine.Length > 0)
                {
                    bool startsScript = line.Length > 0 && line[0] != ' ';
                    bool startsEntry = line.StartsWith("  - ", StringComparison.Ordinal) && previousLine[0] == ' ';
                    if (startsScript || startsEntry)
                        result.Append('\n');
                }

                result.Append(line).Append('\n');
                previousLine = line;
            }

            result.Length--;    // o Split deixa um elemento vazio depois do \n final
            return result.ToString();
        }

        private static YamlMappingNode CreateEntryNode(YamlEntry entry)
        {
            YamlMappingNode node = new YamlMappingNode();
            //if (entry.Index is int index) node.Add("index", CreateIndexNode(index));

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

        private static YamlScalarNode CreateNameNode(string name)
        {
            // Sem aspas, como no template, a não ser que outro leitor de YAML pudesse
            // interpretar o texto como número, booleano ou nulo.
            return new YamlScalarNode(name)
                   {
                       Style = IsAmbiguousPlainScalar(name) ? ScalarStyle.DoubleQuoted : ScalarStyle.Any
                   };
        }

        private static YamlScalarNode CreateMessageNode(string text, bool forceQuotedStyle = false)
        {
            if (!forceQuotedStyle && CanUseLiteralStyle(text))
            {
                return new YamlScalarNode(text.Replace("\r\n", "\n"))
                       {
                           Style = ScalarStyle.Literal
                       };
            }

            return new YamlScalarNode(text)
                   {
                       Style = ScalarStyle.DoubleQuoted
                   };
        }

        private static YamlScalarNode CreateIndexNode(int index)
        {
            // Salva o número sem aspas
            return new YamlScalarNode(index.ToString())
            {
                Style = ScalarStyle.Plain
            };
        }

        private static bool CanUseLiteralStyle(string text)
        {
            // Bloco literal (|) só para texto com várias linhas que o emitter consiga gravar sem perda.
            // Qualquer outro caso fica entre aspas duplas, que preserva o texto exatamente.
            if (!text.Contains('\n') || string.IsNullOrWhiteSpace(text) || char.IsWhiteSpace(text[0]))
                return false;

            // Terminar em 2+ quebras exigiria "|+", onde as linhas em branco depois do bloco fazem parte do valor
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