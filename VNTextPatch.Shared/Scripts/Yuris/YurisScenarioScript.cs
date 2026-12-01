using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using VNTextPatch.Shared.Util;

namespace VNTextPatch.Shared.Scripts.Yuris
{
    public class YurisScenarioScript : IScript
    {
        private string? _lastFolderPath;
        private YurisCommandList? _commandList;
        private YurisEncoding _encoding = YurisEncoding.Default;
        private byte _wordCommandId;
        private byte _returnCodeCommandId;
        private byte _evalCommandId;
        private byte _gosubCommandId;
        private byte _cgCommandId;

        // Colunas de padding por tipo de texto (só valem com MonospacePaddedWrap ligado)
        private const int NarrationColumns = 51;
        private const int DialogueColumns = 49;

        private byte[] _data = [];
        private uint _key;

        private int _instructionsOffset;
        private int _instructionsSize;

        private int _attributeDescriptorsOffset;
        private int _attributeDescriptorsSize;

        private int _attributeValuesOffset;
        private int _attributeValuesSize;

        private int _lineNumbersOffset;
        private int _lineNumbersSize;

        public string Extension => ".ybn";

        public void Load(ScriptLocation location)
        {
            _encoding = YurisEncoding.FromLocation(location);
            LoadCommandListForScript(location);
            _data = File.ReadAllBytes(location.ToFilePath());

            MemoryStream stream = new MemoryStream(_data);
            BinaryReader reader = new BinaryReader(stream);
            int magic = reader.ReadInt32();
            int version = reader.ReadInt32();
            int numInstructions = reader.ReadInt32();
            _instructionsSize = reader.ReadInt32();
            if (_instructionsSize != numInstructions * 4)
                throw new InvalidDataException();

            _attributeDescriptorsSize = reader.ReadInt32();
            _attributeValuesSize = reader.ReadInt32();
            _lineNumbersSize = reader.ReadInt32();
            reader.ReadInt32();

            _instructionsOffset = (int)stream.Position;
            _attributeDescriptorsOffset = _instructionsOffset + _instructionsSize;
            _attributeValuesOffset = _attributeDescriptorsOffset + _attributeDescriptorsSize;
            _lineNumbersOffset = _attributeValuesOffset + _attributeValuesSize;
            if (_lineNumbersOffset + _lineNumbersSize != _data.Length)
                throw new InvalidDataException();

            if (_attributeDescriptorsSize > 0)
                _key = BitConverter.ToUInt32(_data, _attributeDescriptorsOffset + 8);

            ToggleScriptEncryption(_data, _key);
        }

        public IEnumerable<ScriptString> GetStrings()
        {
            foreach (List<YurisAttribute> attrs in GetStringAttributeGroups())
            {
                string str = string.Join("", attrs.Select(a => GetAttributeValue(a)));
                Match dialogueMatch = Regex.Match(str, @"^(?<name>.+?)(?:[「『](?<text>.+)[』」]|(?<text>（.+）))$", RegexOptions.Singleline);
                if (dialogueMatch.Success)
                {
                    yield return new ScriptString(dialogueMatch.Groups["name"].Value, ScriptStringType.CharacterName);
                    yield return new ScriptString(dialogueMatch.Groups["text"].Value, ScriptStringType.Message);
                }
                else
                {
                    yield return new ScriptString(str, ScriptStringType.Message);
                }
            }
        }

        public void WritePatched(IEnumerable<ScriptString> strings, ScriptLocation location)
        {
            using (MemoryStream inputStream = new MemoryStream(_data))
            using (MemoryStream outputStream = new MemoryStream())
            using (IEnumerator<ScriptString> stringEnumerator = strings.GetEnumerator())
            {
                BinaryPatcher patcher = new BinaryPatcher(inputStream, outputStream, a => _attributeValuesOffset + a, o => o - _attributeValuesOffset);
                foreach (List<YurisAttribute> attrs in GetStringAttributeGroups())
                {
                    string? text = GetNextMessage(stringEnumerator);
                    if (text == null)
                        continue; // Translation ran out: leave this group untouched (original bytes get copied by the next CopyUpTo)

                    for (int i = 0; i < attrs.Count; i++)
                    {
                        patcher.CopyUpTo(attrs[i].ValueOffset);

                        byte[] newData;
                        if (i == 0)
                        {
                            newData = SerializeAttributeValue(attrs[i], text);
                        }
                        else
                        {
                            // Blank the remaining parts with a valid empty value (an empty string expression) 
                            // rather than a zero-length one.
                            //newData = Array.Empty<byte>();
                            newData = SerializeAttributeValue(attrs[i], "");
                        }

                        patcher.PatchInt32(attrs[i].DescriptorOffset + 4, newData.Length);
                        patcher.ReplaceBytes(attrs[i].ValueLength, newData);
                    }
                }

                if (stringEnumerator.MoveNext())
                    throw new InvalidDataException("Too many lines in translated script");

                patcher.CopyUpTo(_lineNumbersOffset);

                foreach (YurisAttribute attr in GetAttributes())
                {
                    patcher.PatchAddress(attr.DescriptorOffset + 8);
                }

                int newAttributeValuesSize = (int)patcher.OutputStream.Position - _attributeValuesOffset;
                patcher.PatchInt32(0x14, newAttributeValuesSize);

                patcher.CopyUpTo(_data.Length);

                outputStream.TryGetBuffer(out ArraySegment<byte> newScript);
                ToggleScriptEncryption(newScript.Array, _key);
                using (Stream outputFileStream = File.Open(location.ToFilePath(), FileMode.Create, FileAccess.Write))
                {
                    outputFileStream.Write(new ReadOnlySpan<byte>(newScript.Array, 0, newScript.Count));
                }

                _encoding.EnsureExecutablePatched(location);
            }
        }

        private static string? GetNextMessage(IEnumerator<ScriptString> stringEnumerator)
        {
            if (!stringEnumerator.MoveNext())
                return null;

            if (stringEnumerator.Current.Type == ScriptStringType.CharacterName)
            {
                string name = stringEnumerator.Current.Text;
                if (!stringEnumerator.MoveNext())
                    throw new InvalidDataException("Not enough lines in translated script");

                string text = MonospaceWordWrapper.WrapConfigured(stringEnumerator.Current.Text, DialogueColumns);
                if (text.StartsWith("「") ||
                    text.StartsWith("『") ||
                    text.StartsWith("（"))
                {
                    return name + text;
                }
                else
                {
                    return $"{name}「{text}」";
                }
            }
            else
            {
                return MonospaceWordWrapper.WrapConfigured(stringEnumerator.Current.Text, NarrationColumns);
            }
        }

        private IEnumerable<List<YurisAttribute>> GetStringAttributeGroups()
        {
            // bool gameUsesPageBreaks = GetAttributes().Any(a => (GetAttributeValue(a) ?? "").Contains("\\p"));

            using IEnumerator<YurisAttribute> attrEnumerator = GetAttributes().GetEnumerator();
            List<YurisAttribute> commandAttrs = new List<YurisAttribute>();
            List<YurisAttribute> stringAttrs = new List<YurisAttribute>();
            foreach (YurisCommand command in GetCommands())
            {
                commandAttrs.Clear();
                for (int i = 0; i < command.NumAttributes; i++)
                {
                    if (!attrEnumerator.MoveNext())
                        throw new InvalidDataException();

                    commandAttrs.Add(attrEnumerator.Current);
                }

                IEnumerable<YurisAttribute> commandStringAttrs = GetStringAttributes(command, commandAttrs).Where(a => a.ValueLength > 0);
                if (command.Id == _wordCommandId ||
                    // command.Id == _returnCodeCommandId && commandAttrs[0].ValueLength == 0 && gameUsesPageBreaks ||
                    command.Id == _evalCommandId && !(GetAttributeValue(commandAttrs[0]) ?? "").Contains("\\p"))
                {
                    stringAttrs.AddRange(commandStringAttrs);
                }
                else
                {
                    if (stringAttrs.Count > 0)
                    {
                        yield return stringAttrs;
                        stringAttrs.Clear();
                    }
                    if (command.Id != _returnCodeCommandId && command.Id != _evalCommandId)
                    {
                        foreach (YurisAttribute stringAttr in commandStringAttrs)
                        {
                            yield return new List<YurisAttribute> { stringAttr };
                        }
                    }
                }
            }

            if (stringAttrs.Count > 0)
                yield return stringAttrs;
        }

        private IEnumerable<YurisAttribute> GetStringAttributes(YurisCommand command, List<YurisAttribute> attrs)
        {
            if (command.Id == _wordCommandId ||
                command.Id == _returnCodeCommandId)
            {
                yield return attrs[0];
            }
            else if (command.Id == _evalCommandId)
            {
                if (GetAttributeValue(attrs[0]) != null)
                    yield return attrs[0];
            }
            else if (command.Id == _gosubCommandId)
            {
                string? subName = GetAttributeValue(attrs[0]);
                if (subName == null ||
                    !subName.Equals("ES.CHAR.NAME", StringComparison.InvariantCultureIgnoreCase) &&
                    !subName.Equals("ES.SEL.SET", StringComparison.InvariantCultureIgnoreCase))
                {
                    yield break;
                }

                for (int i = 1; i < attrs.Count; i++)
                {
                    if (string.IsNullOrEmpty(GetAttributeValue(attrs[i])))
                        break;

                    yield return attrs[i];
                }
            }
            else if (command.Id != _cgCommandId)
            {
                foreach (YurisAttribute attr in attrs.Where(a => a.Type == YurisAttributeType.Expression))
                {
                    string? value = GetAttributeValue(attr);
                    if (value != null && StringUtil.ContainsJapaneseText(value))
                        yield return attr;
                }
            }
        }

        private IEnumerable<YurisCommand> GetCommands()
        {
            MemoryStream stream = new MemoryStream(_data);
            BinaryReader reader = new BinaryReader(stream);
            YurisCommand command = new YurisCommand();
            for (stream.Position = _instructionsOffset; stream.Position < _attributeDescriptorsOffset;)
            {
                command.Read(reader);
                yield return command;
            }
        }

        private IEnumerable<YurisAttribute> GetAttributes()
        {
            MemoryStream stream = new MemoryStream(_data);
            BinaryReader reader = new BinaryReader(stream);
            YurisAttribute attr = new YurisAttribute();
            for (stream.Position = _attributeDescriptorsOffset; stream.Position < _attributeValuesOffset;)
            {
                attr.Read(reader, _attributeValuesOffset);
                yield return attr;
            }
        }

        private string? GetAttributeValue(in YurisAttribute attr)
        {
            switch (attr.Type)
            {
                case YurisAttributeType.Raw:
                {
                    YurisControlCodesToStandard(_data, attr.ValueOffset, attr.ValueLength);
                    return StringUtil.SjisEncoding.GetString(_data, attr.ValueOffset, attr.ValueLength);
                }

                case YurisAttributeType.Expression:
                {
                    return YurisExpressionInterpreter.TryEvaluate(
                        _data, attr.ValueOffset, attr.ValueLength, out string? value)
                        ? value
                        : null;
                }

                default:
                    return null;
            }
        }

        private byte[] SerializeAttributeValue(in YurisAttribute attr, string value)
        {
            switch (attr.Type)
            {
                case YurisAttributeType.Raw:
                {
                    byte[] data = _encoding.GetWriteBytes(value);
                    StandardControlCodesToYuris(data, 0, data.Length);
                    return data;
                }

                case YurisAttributeType.Expression:
                {
                    // Some YU-RIS text expressions are built from constant
                    // indexes into $_CHR rather than a pushstring. Preserve
                    // that representation when patching so engine control
                    // codes remain byte values in the character-byte stream.
                    if (value.Length > 0 &&
                        YurisExpressionInterpreter.TryEvaluate(
                            _data, attr.ValueOffset, attr.ValueLength,
                            out _, out byte variableType, out ushort variableId,
                            out bool isCharacterBytes) &&
                        isCharacterBytes)
                    {
                        byte[] characterBytes = _encoding.GetWriteBytes(value);
                        StandardControlCodesToYuris(characterBytes, 0, characterBytes.Length);
                        return BuildCharacterBytesExpression(
                            variableType, variableId, characterBytes);
                    }

                    value = value.Replace("\r", "");
                    value = QuoteString(value);

                    byte[] encoded = _encoding.GetWriteBytes(value);
                    int numBytes = encoded.Length;
                    if (numBytes > ushort.MaxValue)
                        throw new InvalidDataException(
                            $"YU-RIS expression string is too long ({numBytes} bytes).");

                    byte[] data = new byte[3 + numBytes];
                    data[0] = 0x4D;
                    data[1] = (byte)numBytes;
                    data[2] = (byte)(numBytes >> 8);
                    encoded.CopyTo(data, 3);
                    return data;
                }

                default:
                    throw new NotSupportedException();
            }
        }

        private static byte[] BuildCharacterBytesExpression(
            byte variableType, ushort variableId, byte[] bytes)
        {
            if (bytes.Length == 0)
                throw new ArgumentException(
                    "A character-byte expression must contain at least one byte.",
                    nameof(bytes));

            // Each byte is represented by three instructions:
            // preparevarindexation (6 bytes), pushint16 (5 bytes), and
            // performvarindexation (4 bytes). Subsequent values add a
            // three-byte add instruction.
            const int byteExpressionSize = 6 + 5 + 4;
            const int addInstructionSize = 3;
            int length = checked(bytes.Length * byteExpressionSize +
                                 (bytes.Length - 1) * addInstructionSize);

            using MemoryStream stream = new MemoryStream(length);
            using BinaryWriter writer = new BinaryWriter(stream);

            for (int i = 0; i < bytes.Length; i++)
            {
                // preparevarindexation: $_CHR
                writer.Write((byte)0x56);
                writer.Write((ushort)3);
                writer.Write(variableType);
                writer.Write(variableId);

                // pushint16: byte value used as the character-table index
                writer.Write((byte)0x57);
                writer.Write((ushort)2);
                writer.Write((short)bytes[i]);

                // performvarindexation
                writer.Write((byte)0x29);
                writer.Write((ushort)1);
                writer.Write((byte)0);

                if (i > 0)
                {
                    // add: concatenate the character bytes
                    writer.Write((byte)0x2B);
                    writer.Write((ushort)0);
                }
            }

            return stream.ToArray();
        }

        private static string QuoteString(string str)
        {
            // In YU-RIS, strings can normally only be delimited with double or single quotes.
            // However, because the engine doesn't have \" or \' escape sequences,
            // it's not possible to have a string containing both types of quotes -
            // you can only do "'" or '"'. The workaround is to use an entirely different
            // character like ` in the compiled script. This works because the runtime only
            // checks that the first and last character are the same, not what character it is.
            if (str.Contains("`"))
                throw new InvalidDataException($"Message can't contain backticks [{str}]");

            str = StringUtil.EscapeC(str);
            return $"`{str}`";
        }

        private static string UnquoteString(string str)
        {
            str = str.Substring(1, str.Length - 2);
            return StringUtil.UnescapeC(str);
        }

        private static void YurisControlCodesToStandard(byte[] str, int offset, int length)
        {
            for (int i = offset; i < offset + length - 1;)
            {
                if (str[i] != 0xEF)
                {
                    i += StringUtil.IsShiftJisLeadByte(str[i]) ? 2 : 1;
                    continue;
                }

                switch (str[i + 1])
                {
                    case 0xF0:
                        // Line break
                        str[i] = (byte)'\r';
                        str[i + 1] = (byte)'\n';
                        break;

                    case 0xF2:
                        // Page break
                        str[i] = (byte)'\\';
                        str[i + 1] = (byte)'p';
                        break;

                    case 0xF3:
                        // Wait for click
                        str[i] = (byte)'\\';
                        str[i + 1] = (byte)'c';
                        break;

                    case 0xF5:
                        // Unknown
                        str[i] = (byte)'\\';
                        str[i + 1] = (byte)'u';
                        break;
                }
                i += 2;
            }
        }

        private void StandardControlCodesToYuris(byte[] str, int offset, int length)
        {
            for (int i = offset; i < offset + length - 1;)
            {
                if (str[i] == '\r' && str[i + 1] == '\n')
                {
                    // Line break
                    str[i] = 0xEF;
                    str[i + 1] = 0xF0;
                    i += 2;
                }
                else if (str[i] == '\\' && str[i + 1] == 'p')
                {
                    // Page break
                    str[i] = 0xEF;
                    str[i + 1] = 0xF2;
                    i += 2;
                }
                else if (str[i] == '\\' && str[i + 1] == 'c')
                {
                    // Wait for click
                    str[i] = 0xEF;
                    str[i + 1] = 0xF3;
                    i += 2;
                }
                else if (str[i] == '\\' && str[i + 1] == 'u')
                {
                    // Unknown
                    str[i] = 0xEF;
                    str[i + 1] = 0xF5;
                    i += 2;
                }
                else
                {
                    i += _encoding.IsWriteLeadByte(str[i]) ? 2 : 1;
                }
            }
        }

        private void LoadCommandListForScript(ScriptLocation location)
        {
            string folderPath = ((FolderScriptCollection)location.Collection).FolderPath;
            if (folderPath == _lastFolderPath)
                return;

            string filePath = Path.Combine(folderPath, "ysc.ybn");
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Could not find {filePath}");

            _commandList = new YurisCommandList(filePath);
            _wordCommandId = _commandList.GetCommandId("WORD");
            _evalCommandId = _commandList.GetCommandId("_");
            _returnCodeCommandId = _commandList.GetCommandId("RETURNCODE");
            _gosubCommandId = _commandList.GetCommandId("GOSUB");
            _cgCommandId = _commandList.GetCommandId("CG");
            _lastFolderPath = folderPath;
        }

        private static void ToggleScriptEncryption(byte[]? script, uint key)
        {
            if (key == 0 || script == null)
                return;

            int dataOffset = 0x20;
            for (int sizeOffset = 0xC; sizeOffset < 0x1C; sizeOffset += 4)
            {
                int size = BitConverter.ToInt32(script, sizeOffset);
                BinaryUtil.Xor(script, dataOffset, size, key);
                dataOffset += size;
            }
        }
    }
}
