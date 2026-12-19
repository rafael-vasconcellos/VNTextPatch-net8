using System;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VNTextPatch.Shared.Scripts;

namespace VNTextPatch.Shared
{
    public class Inserter
    {
        private static readonly ILogger Logger = AppLogging.Default;
        private readonly IScriptCollection _inputCollection;
        private readonly IScriptCollection _textCollection;
        private readonly IScriptCollection _outputCollection;

        private readonly IScript _textScript;

        private int Translated = 0;
        private int Total = 0;

        public Inserter(IScriptCollection inputCollection, IScriptCollection textCollection, IScriptCollection outputCollection)
        {
            _inputCollection = inputCollection;
            _textCollection = textCollection;
            _outputCollection = outputCollection;

            if (inputCollection.GetType() != outputCollection.GetType())
                throw new ArgumentException("Input and output collections must have the same type");

            _textScript = textCollection.GetTemporaryScript();
        }

        private ISheetStatistics? Statistics
        {
            get { return _textScript as ISheetStatistics; }
        }

        public void PrintStatistics()
        {
            var statistics = Statistics;
            switch (statistics)
            {
                case ISheetStatistics sheetStatistics:
                    Logger.LogInformation($"Total lines: {sheetStatistics.Total}");
                    Logger.LogInformation($"Translated:  {sheetStatistics.Translated,-10} ({(float)sheetStatistics.Translated / sheetStatistics.Total:P2})");
                    Logger.LogInformation($"Checked:     {sheetStatistics.Checked,-10} ({(float)sheetStatistics.Checked / sheetStatistics.Total:P2})");
                    Logger.LogInformation($"Edited:      {sheetStatistics.Edited,-10} ({(float)sheetStatistics.Edited / sheetStatistics.Total:P2})");
                    break;

                default:
                    Logger.LogInformation($"Translated:  {Translated,-10}");
                    Logger.LogInformation($"Total lines: {Total}");
                    Logger.LogInformation($"Rate: {(float)Translated / Total:P2}");
                    break;
            }
        }

        public void InsertOne(string inputScriptName, string textScriptName, string outputScriptName)
        {
            var inputLocation = new ScriptLocation(_inputCollection, inputScriptName);
            var textLocation = new ScriptLocation(_textCollection, textScriptName);
            var outputLocation = new ScriptLocation(_outputCollection, outputScriptName);

            // input and output use the same script (ybn, ks, etc.)
            var inputCollection = _inputCollection as FolderScriptCollection;
            var inputOutputScript = _inputCollection.GetTemporaryScript();
            if (inputCollection is not null && !inputCollection.HasValidExtension(inputScriptName))
                inputOutputScript = FolderScriptCollection.GetTemporaryScriptByExtension(Path.GetExtension(inputScriptName));

            inputOutputScript.Load(inputLocation);
            if (inputOutputScript is StructuredScriptData structured && 
                structured.SupportsStructuredData)
            {
                // Begin with the original binary so any fields not represented
                // in the editable JSON remain byte-for-byte intact.
                Logger.LogInformation($"{inputScriptName}: Importing structured data...");
                _outputCollection.Add(outputScriptName, inputLocation);
                structured.ImportStructuredData(textLocation, outputLocation);
                return;
            }

            else if (!_textCollection.Exists(textScriptName))
            {
                _outputCollection.Add(outputScriptName, new ScriptLocation(_inputCollection, inputScriptName));
                AddInputScriptMessageCount(inputScriptName);
                return;
            }

            _textScript.Load(textLocation);
            List<ScriptString> strings = _textScript.GetStrings().ToList();

            if (strings.Count == 0)
            {
                _outputCollection.Add(outputScriptName, inputLocation);
                AddInputScriptMessageCount(inputScriptName);
                return;
            }

            int inputCount = _inputCollection.GetMessageStrings(inputScriptName).Count;
            int textCount = strings.Count(s => s.Type == ScriptStringType.Message);
            Logger.LogInformation($"{inputScriptName}: {(float)textCount / inputCount:P2} ({textCount})");

            Translated += textCount; Total += inputCount;
            _outputCollection.Add(outputScriptName);
            inputOutputScript.WritePatched(strings, outputLocation);
        }

        public void InsertAll()
        {
            foreach (string inputScriptName in _inputCollection.Scripts
                .Where(script =>
                {
                    if (_textCollection is FolderScriptCollection textCollection)
                        return !Path.GetExtension(script).Equals(textCollection.Extension, StringComparison.OrdinalIgnoreCase);
                    return true;
                }))
            {
                string textScriptName;
                if (!string.IsNullOrEmpty(_inputCollection.GetTemporaryScript().Extension))
                    textScriptName = Path.ChangeExtension(inputScriptName, _textScript.Extension);
                else
                    textScriptName = inputScriptName + _textScript.Extension;

                try
                {
                    InsertOne(inputScriptName, textScriptName, inputScriptName);
                }
                catch (Exception e)
                {
                    Logger.LogError(e.Message);
                }
            }
        }

        private void AddInputScriptMessageCount(string scriptName)
        {
            var inputOutputScript = _inputCollection.GetTemporaryScript();
            inputOutputScript.Load(new ScriptLocation(_inputCollection, scriptName));
            var total = inputOutputScript.GetStrings().Count(s => s.Type == ScriptStringType.Message);
            Statistics?.Total += total;
            Total += total;
        }
    }
}
