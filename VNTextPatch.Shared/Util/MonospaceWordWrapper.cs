// MonospaceWordWrapper.cs
using VNTextPatch.Shared.Util;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using System.Text;
using System.Text.RegularExpressions;


namespace VNTextPatch.Shared.Util
{
    internal class MonospaceWordWrapper : WordWrapper
    {
        public static readonly MonospaceWordWrapper Default = new MonospaceWordWrapper();

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "T is always an int; primitive type conversion, without reflection on members.")]
        private MonospaceWordWrapper()
            : this(GlobalVariables.WrapColumns
                   ?? AppSettings.Configuration.GetValue<int>("MonospaceCharactersPerLine", DefaultAppSettings.MonospaceCharactersPerLine))
        {
        }

        public MonospaceWordWrapper(int charactersPerLine)
        {
            LineWidth = charactersPerLine;
        }

        public static string WrapConfigured(string text, int? PaddingColumns = null)
        {
            if (!MonospacePadding.PaddedWrap)
                return Default.Wrap(text);

            int paddingColumns = PaddingColumns ?? MonospacePadding.PaddingColumns;
            return Default.WrapPadded(text, paddingColumns, null, paddingColumns - MonospacePadding.Margin);
        }

        // Para motores que quebram linha sozinhos por contagem de colunas e não aceitam código de quebra:
        // completa cada linha com espaços até PaddedColumns, sem separador, para a próxima palavra cair na linha seguinte.
        public string WrapPadded(string text, int PaddingColumns, Regex? controlCodePattern = null)
        {
            return WrapPadded(text, PaddingColumns, controlCodePattern, LineWidth);
        }

        public string WrapPadded(string text, int PaddingColumns, Regex? controlCodePattern, int? lineWidth)
        {
            StringBuilder result = new StringBuilder();
            string[] paragraphs = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
            for (int p = 0; p < paragraphs.Length; p++)
            {
                string paragraph = paragraphs[p];
                int lineStartPos = 0;
                foreach (int lineEndPos in GetWrapPositions(paragraph, controlCodePattern, lineWidth))
                {
                    if (lineEndPos == lineStartPos)
                        continue;

                    result.Append(paragraph, lineStartPos, lineEndPos - lineStartPos);

                    bool isLastLine = lineEndPos >= paragraph.Length && p == paragraphs.Length - 1;
                    if (!isLastLine)
                        result.Append(' ', Math.Max(0, PaddingColumns - GetTextWidth(paragraph, lineStartPos, lineEndPos - lineStartPos)));

                    lineStartPos = lineEndPos;
                    while (lineStartPos < paragraph.Length && paragraph[lineStartPos] == ' ')
                    {
                        lineStartPos++;
                    }
                }
            }
            return result.ToString();
        }

        protected override int GetTextWidth(string text, int offset, int length)
        {
            if (!MonospacePadding.PaddedWrap) return length;

            int width = 0;
            for (int i = offset; i < offset + length; i++)
                width += text[i] > 0x7F ? 2 : 1;
            return width;
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "T is always a primitive type conversion, without reflection on members.")]
    internal static class MonospacePadding
    {
        public static readonly bool PaddedWrap = AppSettings.Configuration.GetValue<bool>("MonospacePaddedWrap", DefaultAppSettings.MonospacePaddedWrap);
        public static readonly int PaddingColumns = AppSettings.Configuration.GetValue<int>("MonospacePaddingColumns", DefaultAppSettings.MonospacePaddingColumns);
        public static readonly int Margin = AppSettings.Configuration.GetValue<int>("MonospacePaddingMargin", DefaultAppSettings.MonospacePaddingMargin);
    }
}
