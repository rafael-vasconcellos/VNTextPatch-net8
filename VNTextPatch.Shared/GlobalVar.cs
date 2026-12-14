using System.Collections.Generic;

public static class GlobalVariables
{
    public static bool ReadUtf8 = false;
    public static bool WriteUtf8 = false;
    public static bool NoWrap = false;
    public static HashSet<string> jisStrings = new HashSet<string>();
    public static string OutputFormat = ".jsonl";
} 