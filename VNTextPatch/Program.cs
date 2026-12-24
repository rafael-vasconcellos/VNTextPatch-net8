using System;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using VNTextPatch.Archives;
using VNTextPatch.Shared;
using VNTextPatch.Shared.Scripts;
using VNTextPatch.Shared.Util;

namespace VNTextPatch
{
    public static class Program
    {
        private static readonly ILogger Logger = AppLogging.Default;
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString()
            ?? "0.0.0";
        public static void Main(string[] args)
        {
            Console.WriteLine($"\nVNTextPatch v. {Version}\n");
            Options options = Options.Parse(args, out args);
            if (args.Contains("-h") || args.Contains("--help") || args.Length < 2)
            {
                PrintUsage();
                return;
            }

            try
            {
                string operation = args[0];
                switch (operation)
                {
                    case "extractlocal":
                        ExtractLocal(args, options);
                        break;

                    case "insertlocal":
                        InsertLocal(args, options);
                        break;
                    
                    case "listfiles":
                        var archive = new Archive(args[1], options.EncriptionKey);
                        archive.ListFiles(args.Contains("--recursive"));
                        break;
                    
                    case "unpacklocal":
                        var archive2 = new Archive(args[1], options.EncriptionKey);
                        archive2.UnpackLocal(args.GetOrDefault(2), args.Length==4? args[3] : null);
                        break;
                    
                    case "packlocal":
                        string? pathToPack = args.GetOrDefault(1);
                        string? outputPath = args.GetOrDefault(2);
                        if (pathToPack == null || outputPath == null)
                        {
                            PrintUsage();
                            return;
                        }

                        Archive.PackLocal(pathToPack, outputPath, options.EncriptionKey);
                        break;

                    case "insertgdocs":
                        InsertGoogleDocs(args, options);
                        break;

                    default:
                        Logger.LogError($"Unknown operation: {operation}");
                        PrintUsage();
                        break;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex.Message);
            }
        }

        private static void ExtractLocal(string[] args, Options options)
        {
            if (args.Length != 3)
            {
                PrintUsage();
                return;
            }

            string inputPath = Path.GetFullPath(args[1]);
            string textPath = Path.GetFullPath(args[2]);


            ScriptLocation inputLocation;
            if (!TryParseLocalPath(inputPath, options.Format, out inputLocation))
                return;

            if (!Directory.Exists(textPath) && IsValidDirectoryPath(textPath)) 
                Directory.CreateDirectory(textPath);

            ScriptLocation textLocation = GetLocalTextScriptLocation(inputLocation, textPath);
            Extracter extracter = new Extracter((FolderScriptCollection)inputLocation.Collection, textLocation.Collection);
            try
            {
                
                if (inputLocation.ScriptName != null)
                    extracter.ExtractOne(inputLocation.ScriptName, textLocation.ScriptName);
                else
                    extracter.ExtractAll();

                extracter.PrintExtractionStatistics();
                AppSettings.CreateFile(Path.GetDirectoryName(textPath)!);
            }
            finally
            {
                IDisposable? textCollection = textLocation.Collection as IDisposable;
                textCollection?.Dispose();

                if (extracter.TotalLines == 0)
                    (textLocation.Collection as IEmptyExtractionCleanup)?.CleanupEmptyExtraction();
            }


            CharacterNames.Save();
        }

        private static void InsertLocal(string[] args, Options options)
        {
            if (args.Length != 4 && args.Length != 5)
            {
                PrintUsage();
                return;
            }

            string inputPath = Path.GetFullPath(args[1]);
            string textPath = Path.GetFullPath(args[2]);
            string outputPath = Path.GetFullPath(args[3]);
            string? sjisExtPath = args.Length > 4 ? Path.GetFullPath(args[4]) : null;

            ScriptLocation inputLocation;
            if (!TryParseLocalPath(inputPath, options.Format, out inputLocation))
                return;

            if (FolderScriptCollection.IsSameOrWithinDirectory(outputPath, inputPath))
                throw new InvalidOperationException($"{outputPath} is within {inputPath}");

            if (!Directory.Exists(outputPath) && IsValidDirectoryPath(outputPath)) 
                Directory.CreateDirectory(outputPath);

            ScriptLocation textLocation = GetLocalTextScriptLocation(inputLocation, textPath);
            if (sjisExtPath == null)
            {
                var dirPath = inputLocation.ScriptName != null ? Path.GetDirectoryName(outputPath) : outputPath;
                sjisExtPath = Path.Combine(dirPath!, "sjis_ext.bin");
            }

            if (File.Exists(sjisExtPath))
                StringUtil.SjisTunnelEncoding.SetMappingTable(File.ReadAllBytes(sjisExtPath));

            try
            {
                Inserter inserter;
                if (inputLocation.ScriptName != null)
                {
                    ScriptLocation outputLocation = CreateOutputLocation(inputLocation, outputPath);
                    inserter = new Inserter((FolderScriptCollection)inputLocation.Collection, textLocation.Collection, outputLocation.Collection);
                    inserter.InsertOne(inputLocation.ScriptName, textLocation.ScriptName, outputLocation.ScriptName);
                }
                else
                {
                    FolderScriptCollection inputCollection = (FolderScriptCollection)inputLocation.Collection;
                    FolderScriptCollection outputCollection = inputCollection.CreateSibling(outputPath);
                    inserter = new Inserter(inputCollection, textLocation.Collection, outputCollection);
                    inserter.InsertAll();
                }

                byte[] sjisExtContent = StringUtil.SjisTunnelEncoding.GetMappingTable();
                if (sjisExtContent.Length > 0)
                {
                    File.WriteAllBytes(sjisExtPath, sjisExtContent);
                }

                inserter.PrintStatistics();
            }
            finally
            {
                IDisposable? textCollection = textLocation.Collection as IDisposable;
                textCollection?.Dispose();
            }
        }

        private static void InsertGoogleDocs(string[] args, Options options)
        {
            if (args.Length != 4 && args.Length != 5)
            {
                PrintUsage();
                return;
            }

            string inputPath = Path.GetFullPath(args[1]);
            string spreadsheetId = args[2];
            string outputPath = Path.GetFullPath(args[3]);
            string? sjisExtPath = args.Length > 4 ? Path.GetFullPath(args[4]) : null;

            ScriptLocation inputLocation;
            if (!TryParseLocalPath(inputPath, options.Format, out inputLocation))
                return;

            var textCollection = GoogleDocsScriptFactory.Build(spreadsheetId);

            if (sjisExtPath == null)
            {
                var dirPath = inputLocation.ScriptName != null ? Path.GetDirectoryName(outputPath) : outputPath;
                sjisExtPath = Path.Combine(dirPath!, "sjis_ext.bin");
            }

            if (File.Exists(sjisExtPath))
                StringUtil.SjisTunnelEncoding.SetMappingTable(File.ReadAllBytes(sjisExtPath));

            string textScriptName;

            Inserter inserter;
            if (inputLocation.ScriptName != null)
            {
                textScriptName = Path.GetFileNameWithoutExtension(inputPath);
                ScriptLocation outputLocation = CreateOutputLocation(inputLocation, outputPath);
                inserter = new Inserter((FolderScriptCollection)inputLocation.Collection, textCollection, outputLocation.Collection);
                inserter.InsertOne(inputLocation.ScriptName, textScriptName, outputLocation.ScriptName);
            }
            else
            {
                FolderScriptCollection inputCollection = (FolderScriptCollection)inputLocation.Collection;
                FolderScriptCollection outputCollection = inputCollection.CreateSibling(outputPath);
                inserter = new Inserter(inputCollection, textCollection, outputCollection);
                inserter.InsertAll();
            }

            byte[] sjisExtContent = StringUtil.SjisTunnelEncoding.GetMappingTable();
            if (sjisExtContent.Length > 0)
                File.WriteAllBytes(sjisExtPath, sjisExtContent);

            inserter.PrintStatistics();
        }

        private static ScriptLocation CreateOutputLocation(
            ScriptLocation inputLocation, string outputPath)
        {
            if (inputLocation.Collection is not FolderScriptCollection inputCollection)
                throw new InvalidOperationException("File-based insertion requires a folder-backed input collection.");

            string outputDirectory = Path.GetDirectoryName(outputPath) ??
                throw new InvalidOperationException($"Could not determine output directory for {outputPath}.");

            Directory.CreateDirectory(outputDirectory);
            FolderScriptCollection outputCollection = inputCollection.CreateSibling(outputDirectory);
            return new ScriptLocation(outputCollection, Path.GetFileName(outputPath));
        }

        private static ScriptLocation GetLocalTextScriptLocation(ScriptLocation inputLocation, string textPath)
        {
            if (Directory.Exists(textPath))
            {
                if (inputLocation.ScriptName != null)
                    throw new ArgumentException("Input path and script path must be of the same type (file or folder).");

                FolderScriptCollection collection = FolderScriptCollection.Create(textPath);
                return new ScriptLocation(collection: collection, scriptName: null);
            }

            string? scriptName = inputLocation.ScriptNameWithoutExtension;
            switch (Path.GetExtension(textPath)?.ToLower())
            {
                case ".json":
                    if (inputLocation.ScriptName == null)
                        throw new ArgumentException("Input path and script path must be of the same type (file or folder).");

                    return ScriptLocation.FromFilePath(textPath);

                case ".xlsx":
                    var collection = ExcelScriptCollectionFactory.Build(textPath);
                    return new ScriptLocation(collection, scriptName);
                case ".yaml" or ".yml":
                    var yamlCollection = new YamlScriptCollection(textPath);
                    return new ScriptLocation(yamlCollection, scriptName);
                case ".md":
                    var mdCollection = new MarkdownScriptCollection(textPath);
                    return new ScriptLocation(mdCollection, scriptName);

                default:
                    throw new ArgumentException("Script path must be a .json or .xlsx file or an existing folder");
            }
        }

        private static bool TryParseLocalPath(string path, string? format, out ScriptLocation location)
        {
            location = new ScriptLocation();

            if (File.Exists(path))
            {
                location = ScriptLocation.FromFilePath(path, format);
                return true;
            }

            if (Directory.Exists(path))
            {
                string? firstFilePath = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).FirstOrDefault();
                if (firstFilePath == null)
                {
                    Logger.LogError($"Folder {path} is empty");
                    return false;
                }

                FolderScriptCollection collection = FolderScriptCollection.Build(path, null, format);
                location = new ScriptLocation(collection: collection, scriptName: null);
                return true;
            }

            Logger.LogError($"File/folder {path} does not exist");
            return false;
        }

        private static bool IsValidDirectoryPath(string path)
        {
            //Console.WriteLine(path);
            string? pathExtension = Path.GetExtension(path);
            if (string.IsNullOrWhiteSpace(path))
                return false;

            if (pathExtension != null && pathExtension.Length > 0)
                return false;

            try
            {
                Path.GetFullPath(path);
                return true;
            }
            catch
            {
                //Console.WriteLine(e);
                return false;
            }
        }

        private static void PrintUsage()
        {
            string? assemblyName = Assembly.GetExecutingAssembly().GetName().Name;
            Console.WriteLine($"Usage:\n");

            Console.WriteLine($"{assemblyName} extractlocal <source> <scripts>");
            Console.WriteLine($"{assemblyName} insertlocal <source> <scripts> <patched>");
            Console.WriteLine($"{assemblyName} insertgdocs <source> <spreadsheetId> <patched>\n");
            Console.WriteLine($"    <source>     folder containing original game files");
            Console.WriteLine($"    <scripts>    folder to receive text files");
            Console.WriteLine($"    <patched>    folder to receive patched game files");
            Console.WriteLine($"    <spreadsheetId>    ID of a Google Docs spreadsheet\n");

            Console.WriteLine($"Packing:\n");
            Console.WriteLine($"{assemblyName} listfiles <packedfile>");
            Console.WriteLine($"    options:     --recursive");
            Console.WriteLine($"{assemblyName} unpacklocal <packedfile> <output dir> <path to extract>");
            Console.WriteLine($"{assemblyName} packlocal <source dir> <packedfile>\n");
            Console.WriteLine($"    <packedfile>     Packed file to Unpack/Create/Browse");
            Console.WriteLine($"    <output dir>     Directory to put the unpacked files");
            Console.WriteLine($"    <path to extract>     Optional: Select the files to be unpacked. Performs a partial unpack");
            Console.WriteLine($"    <source dir>          Directory to be packed\n");

            Console.WriteLine($"Excel:\n");
            Console.WriteLine($"{assemblyName} extractlocal <source> <script.xlsx>");
            Console.WriteLine($"{assemblyName} insertlocal <source> <script.xlsx> <patched>\n");

            Console.WriteLine($"YAML/YML:\n");
            Console.WriteLine($"{assemblyName} extractlocal <source> <script.yaml>");
            Console.WriteLine($"{assemblyName} insertlocal <source> <script.yaml> <patched>\n");

            Console.WriteLine($"YAML/YML wrapped in markdown with VNDB data:\n");
            Console.WriteLine($"{assemblyName} extractlocal <source> <v2002.md>");
            Console.WriteLine($"{assemblyName} insertlocal <source> <v2002.md> <patched>\n");

            Console.WriteLine($"Options:");
            Console.WriteLine($"    -h, --help    Displays this screen");
            Console.WriteLine($"    --output=<value>    Output format of the script text files. JSON or JSONL. Default is JSONL");
        }

        private class Options
        {
            public string? EncriptionKey;
            public string? PackVersion;
            public static Options Parse(string[] args, out string[] unnamedArgs)
            {
                Options options = new Options();
                List<string> unnamedArgsList = new List<string>();
                foreach (string arg in args)
                {
                    if (arg == "--read-utf8")
                    {
                        GlobalVariables.ReadUtf8 = true;
                        continue;
                    }
                    if (arg == "--write-utf8")
                    {
                        GlobalVariables.WriteUtf8 = true;
                        continue;
                    }
                    if (arg == "--no-wrap")
                    {
                        GlobalVariables.NoWrap = true;
                        continue;
                    }
                    if (arg.StartsWith("-j"))
                    {
                        GlobalVariables.jisStrings.Add(arg.Substring(2));
                        continue;
                    }
                    Match match = Regex.Match(arg, @"--(?<name>\w+)=(?<value>.*)$"); //--nome=valor
                    if (!match.Success)
                    {
                        unnamedArgsList.Add(arg);
                        continue;
                    }

                    string name = match.Groups["name"].Value;
                    string value = match.Groups["value"].Value;
                    switch (name)
                    {
                        case "format":
                            options.Format = value;
                            break;
                        case "output":
                            GlobalVariables.OutputFormat = "." + value;
                            break;
                        case "wrap":
                            if (!int.TryParse(value, out int columns) || columns <= 0)
                                throw new ArgumentException($"--wrap expects a positive integer, got '{value}'.");
                            GlobalVariables.WrapColumns = columns;
                            break;
                        case "key":
                            options.EncriptionKey = value;
                            break;
                        case "version":
                            options.PackVersion = value;
                            break;
                    }
                }

                unnamedArgs = unnamedArgsList.ToArray();
                return options;
            }

            public string? Format
            {
                get;
                private set;
            }
        }
    }
}
