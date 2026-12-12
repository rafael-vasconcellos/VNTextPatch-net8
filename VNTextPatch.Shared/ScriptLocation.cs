using System;
using System.IO;
using VNTextPatch.Shared.Scripts;

namespace VNTextPatch.Shared
{
    public struct ScriptLocation
    {
        public ScriptLocation(IScriptCollection collection, string scriptName)
        {
            Collection = collection;
            ScriptName = scriptName;
        }

        public IScriptCollection Collection;
        public string ScriptName;

        public string ScriptNameWithoutExtension
        {
            get
            {
                return Path.GetFileNameWithoutExtension(ScriptName);
            }
        }

        public string ScriptNameExtension
        {
            get
            {
                return Path.GetExtension(ScriptName);
            }
        }

        public string ToFilePath()
        {
            if (Collection is FolderScriptCollection folder)
                return folder.GetFilePath(ScriptName);

            //throw new InvalidOperationException();
            return Collection.Name;
        }

        public string ToFolderPath()
        {
            return Path.GetDirectoryName(ToFilePath())
                ?? throw new Exception("Directory is null.");
        }

        public override string ToString()
        {
            return $"{Collection.Name}\\{ScriptName}";
        }

        public static ScriptLocation FromFilePath(
            IEnumerable<string> path, IScriptCollection? collection = null)
        {
            return FromFilePath(Path.Combine(path.ToArray()), collection);
        }

        public static ScriptLocation FromFilePath(
            string filePath, IScriptCollection? collection, string? format = null)
        {
            if (collection != null) return Build(collection, Path.GetFileName(filePath));
            return FromFilePath(filePath, format);
        }

        public static ScriptLocation FromFilePath(string filePath, string? format = null)
        {
            IScriptCollection collection = FolderScriptCollection.CreateForFile(filePath, format);
            return new ScriptLocation(collection, Path.GetFileName(filePath));
        }

        public static ScriptLocation Build(IScriptCollection collection, string scriptName)
        {
            return new ScriptLocation(collection, scriptName);
        }

    }

}
