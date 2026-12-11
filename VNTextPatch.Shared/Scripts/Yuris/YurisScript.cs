using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VNTextPatch.Shared.Scripts.Yuris
{
    public class YurisScript : StructuredScriptData, IScript
    {
        public string Extension => ".ybn";

        public override string TargetExtension
        {
            get
            {
                if (_innerScript is StructuredScriptData innerScript) return innerScript.TargetExtension;
                return base.TargetExtension;
            }
        }

        private IScript? _innerScript;

        public void Load(ScriptLocation location)
        {
            _innerScript = null;

            string? magic = ReadMagic(location);
            _innerScript = magic switch
                           {
                               "YSTB" => new YurisScenarioScript(),
                               "YSCF" => new YurisConfigScript(),
                               "YSTL" => new YurisScriptList(),
                               // YSVR is parsed by YurisVariableScript when explicitly
                               // requested, but is intentionally excluded from automatic
                               // text extraction. YSCF remains automatically exportable.
                               //"YSVR" => new YurisVariableScript(),
                               _ => null
                           };
            _innerScript?.Load(location);
        }

        public override bool SupportsStructuredData =>
            _innerScript is StructuredScriptData structured && structured.SupportsStructuredData;

        public override void ExportStructuredData(ScriptLocation destination)
        {
            if (_innerScript is not StructuredScriptData structured || !structured.SupportsStructuredData)
                throw new NotSupportedException("The loaded YU-RIS resource does not expose structured data.");

            structured.ExportStructuredData(destination);
        }

        public override void ImportStructuredData(ScriptLocation source, ScriptLocation destination)
        {
            if (_innerScript is not StructuredScriptData structured || !structured.SupportsStructuredData)
                throw new NotSupportedException("The loaded YU-RIS resource does not expose structured data.");

            structured.ImportStructuredData(source, destination);
        }

        public IEnumerable<ScriptString> GetStrings()
        {
            return _innerScript?.GetStrings() ?? Enumerable.Empty<ScriptString>();
        }

        public void WritePatched(IEnumerable<ScriptString> strings, ScriptLocation location)
        {
            _innerScript?.WritePatched(strings, location);
        }

        private static string? ReadMagic(ScriptLocation location)
        {
            using Stream stream = File.OpenRead(location.ToFilePath());
            byte[] magic = new byte[4];
            if (stream.Read(magic, 0, magic.Length) < magic.Length)
                return null;

            return Encoding.ASCII.GetString(magic);
        }
    }
}
