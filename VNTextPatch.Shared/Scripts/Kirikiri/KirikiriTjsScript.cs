using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Dispatches TJS files to the compiled-bytecode or plain-text parser
    /// according to the file's magic signature.
    /// </summary>
    public class KirikiriTjsScript : IScript
    {
        private IScript? _innerScript;

        public string Extension => ".tjs";

        public void Load(ScriptLocation location)
        {
            _innerScript = null;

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

            _innerScript = isCompiled
                ? new KirikiriTjsCompiledScript()
                : new KirikiriTjsTextScript();

            _innerScript.Load(location);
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
