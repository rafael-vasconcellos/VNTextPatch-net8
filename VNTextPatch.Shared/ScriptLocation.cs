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

        public string ToFilePath()
        {
            if (Collection is FolderScriptCollection folder)
                return folder.GetFilePath(ScriptName);

            //throw new InvalidOperationException();
            return Collection.Name;
        }

        public override string ToString() => ToRelativePath();

        public string ToRelativePath() =>
            Path.GetRelativePath(Directory.GetCurrentDirectory(), ToFilePath());

        public string ToFolderPath()
        {
            return Path.GetDirectoryName(ToFilePath())
                ?? throw new Exception("Directory is null.");
        }

        /// <summary>The folder the collection was opened on, not the script's own subfolder.</summary>
        public string ToRootFolderPath() =>
            Collection is FolderScriptCollection folder? 
                folder.FolderPath
                : ToFolderPath();

        // scriptName and filePath are different entities
        public static ScriptLocation Build(
            string? scriptName, IScriptCollection? collection, string filePath, string? format = null)
        {
            if (collection != null && scriptName != null) 
                return new ScriptLocation(collection, scriptName);

            return FromFilePath(filePath, format);
        }

        public static ScriptLocation FromFilePath(string filePath, string? format = null)
        {
            IScriptCollection collection = FolderScriptCollection.CreateForFile(filePath, format);
            return new ScriptLocation(collection, Path.GetFileName(filePath));
        }

        public static ScriptLocation Build(string scriptName, IScriptCollection collection) =>
            new ScriptLocation(collection, scriptName);

    }

}
