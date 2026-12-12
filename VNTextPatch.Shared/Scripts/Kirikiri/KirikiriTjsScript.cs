using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Dispatches TJS files to the compiled-bytecode or plain-text parser
    /// according to the file's magic signature. Compiled files expose their
    /// strings as a regular script; plain-text files expose labeled strings
    /// through <see cref="StructuredScriptData"/>.
    /// </summary>
    public class KirikiriTjsScript : StructuredScriptData, IScript
    {
        private IScript? _innerScript;
        private KirikiriTjsTextScript? _textScript;

        public string Extension => ".tjs";

        public override string TargetExtension =>
            _textScript?.TargetExtension ?? base.TargetExtension;

        public override IScriptCollection GetCollection(string scriptName, string folderPath) =>
            _textScript?.GetCollection(scriptName, folderPath) ?? base.GetCollection(scriptName, folderPath);

        public void Load(ScriptLocation location)
        {
            _innerScript = null;
            _textScript = null;

            byte[] magic = new byte[KirikiriTjsCompiledScript.MagicLength];
            int magicLength = 0;

            using (Stream stream = File.OpenRead(location.ToFilePath()))
            {
                while (magicLength < magic.Length)
                {
                    int bytesRead = stream.Read(
                        magic, magicLength, magic.Length - magicLength);

                    if (bytesRead == 0)
                        break;

                    magicLength += bytesRead;
                }
            }

            bool isCompiled = magicLength == magic.Length &&
                              KirikiriTjsCompiledScript.HasMagic(magic);

            if (isCompiled)
            {
                _innerScript = new KirikiriTjsCompiledScript();
                _innerScript.Load(location);
            }
            else
            {
                _textScript = new KirikiriTjsTextScript();
                _textScript.Load(location);
            }
        }

        public override bool SupportsStructuredData => _textScript?.SupportsStructuredData ?? false;

        public override void ExportStructuredData(ScriptLocation destination)
        {
            if (_textScript == null)
                throw new NotSupportedException("The loaded TJS file does not expose structured data.");

            _textScript.ExportStructuredData(destination);
        }

        public override void ImportStructuredData(ScriptLocation source, ScriptLocation destination)
        {
            if (_textScript == null)
                throw new NotSupportedException("The loaded TJS file does not expose structured data.");

            _textScript.ImportStructuredData(source, destination);
        }

        public IEnumerable<ScriptString> GetStrings()
        {
            return _innerScript?.GetStrings() ?? Enumerable.Empty<ScriptString>();
        }

        public void WritePatched(IEnumerable<ScriptString> strings, ScriptLocation location)
        {
            _innerScript?.WritePatched(strings, location);
        }
    }
}