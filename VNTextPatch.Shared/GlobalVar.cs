using System.Collections.Generic;

public static class GlobalVariables
{
    public static bool ReadUtf8 = false;
    public static bool WriteUtf8 = false;
    public static bool NoWrap = false;
    // Set by --wrap=N: forces monospace wrapping at N characters per line.
    public static int? WrapColumns;
    public static HashSet<string> jisStrings = new HashSet<string>();
    public static string OutputFormat = ".jsonl";
} 