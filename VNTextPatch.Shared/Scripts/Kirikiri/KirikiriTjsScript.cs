using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VNTextPatch.Shared.Scripts.Kirikiri
{
    /// <summary>
    /// Dispatches TJS files to the compiled-bytecode or plain-text parser
    /// according to the file's magic signature.
    /// </summary>
    public sealed class KirikiriTjsScript : IScript
    {
        private static readonly byte[] CompiledMagic =
            { 0x54, 0x4A, 0x53, 0x32, 0x31, 0x30, 0x30, 0x00 };

        private IScript? _innerScript;

        public string Extension => ".tjs";

        public void Load(ScriptLocation location)
        {
            _innerScript = null;

            byte[] magic;
            using (Stream stream = File.OpenRead(location.ToFilePath()))
            {
                magic = new byte[CompiledMagic.Length];
                int bytesRead = stream.Read(magic, 0, magic.Length);
                if (bytesRead != magic.Length)
                    magic = magic.Take(bytesRead).ToArray();
            }

            _innerScript = magic.SequenceEqual(CompiledMagic)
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
