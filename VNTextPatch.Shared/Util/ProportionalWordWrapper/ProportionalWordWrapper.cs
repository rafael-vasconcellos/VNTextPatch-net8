using Microsoft.Extensions.Configuration;

namespace VNTextPatch.Shared.Util
{
    internal class ProportionalWordWrapper
    {
        public static readonly WordWrapper Default = Create("ProportionalLineWidth");

        public static readonly WordWrapper Secondary = Create("SecondaryProportionalLineWidth");

        private static WordWrapper Create(string lineWidthKey)
        {
            if (GlobalVariables.WrapColumns is int columns)
                return new MonospaceWordWrapper(columns);

            return Build("ProportionalFontName", "ProportionalFontSize", "ProportionalFontBold", lineWidthKey);
        }

        public static ITextMeasurer Build(string fontName, string fontSize, string fontBold, string lineWidth)
        {
            try
            {
                var name = AppSettings.Configuration[fontName] ?? DefaultAppSettings.FontName;
                var size = GetInt(fontSize, DefaultAppSettings.FontSize);
                var bold = GetBool(fontBold, DefaultAppSettings.FontBold);
                var width = GetInt(
                    lineWidth,
                    lineWidth.Contains("Secondary")? 
                        DefaultAppSettings.SecondaryProportionalLineWidth
                         : DefaultAppSettings.ProportionalLineWidth
                );

#if WINDOWS
                return new WindowsTextMeasurer(name, size, bold, width);
#else
                return new SkiaTextMeasurer(name, 0, bold, width);
#endif
            }
            catch (Exception e)
            {
                Console.Write(e);
                throw; // Preserva a stack trace
            }

        }

        private static int GetInt(string key, int defaultValue)
        {
            return int.TryParse(AppSettings.Configuration[key], out var value)
                ? value
                : defaultValue;
        }

        private static bool GetBool(string key, bool defaultValue)
        {
            return bool.TryParse(AppSettings.Configuration[key], out var value)
                ? value
                : defaultValue;
        }

    }
}