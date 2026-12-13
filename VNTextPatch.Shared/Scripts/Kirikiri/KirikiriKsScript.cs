using System.Collections.Generic;
using System.Linq;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Dispatches KAG/KiriKiri .ks files to either the scenario parser or the
    /// structured auxiliary-content parser.
    /// </summary>
    public class KirikiriKsScript : StructuredScriptData, IScript
    {
        private KirikiriKsScenarioScript? _scenarioScript;
        private KirikiriKsAuxiliaryScript? _auxiliaryScript;

        public string Extension => ".ks";

        public override string TargetExtension =>
            _auxiliaryScript?.TargetExtension ?? base.TargetExtension;

        public override IScriptCollection GetCollection(string scriptName, string folderPath) =>
            _auxiliaryScript?.GetCollection(scriptName, folderPath) ??
            base.GetCollection(scriptName, folderPath);

        public void Load(ScriptLocation location)
        {
            _scenarioScript = null;
            _auxiliaryScript = null;

            KirikiriKsScenarioScript scenario = new KirikiriKsScenarioScript();
            scenario.Load(location);

            if (scenario.GetStrings().Any())
            {
                _scenarioScript = scenario;
            }
            else
            {
                KirikiriKsAuxiliaryScript auxiliary = new KirikiriKsAuxiliaryScript();
                auxiliary.Load(location);
                _auxiliaryScript = auxiliary;
            }
        }

        public override bool SupportsStructuredData =>
            _auxiliaryScript?.SupportsStructuredData ?? false;

        public override void ExportStructuredData(ScriptLocation destination)
        {
            if (_auxiliaryScript == null || !_auxiliaryScript.SupportsStructuredData)
                throw new System.NotSupportedException(
                    "The loaded KiriKiri KS scenario does not expose structured auxiliary data.");

            _auxiliaryScript.ExportStructuredData(destination);
        }

        public override void ImportStructuredData(ScriptLocation source, ScriptLocation destination)
        {
            if (_auxiliaryScript == null || !_auxiliaryScript.SupportsStructuredData)
                throw new System.NotSupportedException(
                    "The loaded KiriKiri KS scenario does not expose structured auxiliary data.");

            _auxiliaryScript.ImportStructuredData(source, destination);
        }

        public IEnumerable<ScriptString> GetStrings()
        {
            return _scenarioScript?.GetStrings() ?? Enumerable.Empty<ScriptString>();
        }

        public void WritePatched(IEnumerable<ScriptString> strings, ScriptLocation location)
        {
            _scenarioScript?.WritePatched(strings, location);
        }
    }
}
