using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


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
            return _scripts.ContainsKey(Key(scriptName));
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

        // Script names reach the collection both with the ".yaml" extension (text
        // script names built by Extracter/Inserter) and without it (single-file mode).
        // Only that suffix is stripped, so dotted base names such as "scene.01" stay intact.
        private static string Key(string scriptName)
        {
            return scriptName.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)
                ? scriptName[..^".yaml".Length]
                : scriptName;
        }

        internal List<YamlEntry> GetEntries(string scriptName)
        {
            if (string.IsNullOrEmpty(scriptName))
                throw new Exception("Argument is empty.");

            string scriptKey = Key(scriptName);
            if (!_scripts.ContainsKey(scriptKey))
                throw new Exception($"Script '{scriptName}' was not found.");

            return _scripts[scriptKey];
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
            var scriptKey = Key(scriptName);
            if (!_scripts.ContainsKey(scriptKey))
                _scriptNames.Add(scriptKey);

            _scripts[scriptKey] = entries;
            _isDirty = true;
        }

        private void Read(TextReader reader)
        {
            foreach (KeyValuePair<string, List<YamlEntry>> script in YamlScriptSerializer.ReadDialogueScripts(reader, Name))
            {
                _scriptNames.Add(script.Key);
                _scripts[script.Key] = script.Value;
            }
        }

        public string GetYamlString()
        {
            return YamlScriptSerializer.SerializeDialogueScripts(
                _scriptNames.Select(scriptName => 
                    new KeyValuePair<string, List<YamlEntry>>(scriptName, _scripts[scriptName])
                )
            );
        }

        public void Save()
        {
            YamlScriptSerializer.WriteFile(Name, GetYamlString());
        }
    }
}