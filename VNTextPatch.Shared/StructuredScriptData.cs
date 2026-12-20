using Microsoft.Extensions.Logging;
using VNTextPatch.Shared.Scripts;

namespace VNTextPatch.Shared
{
    /// <summary>
    /// Base class for scripts whose useful data is structured metadata
    /// rather than translatable dialogue lines. The structure is exported to
    /// the text collection and can later be imported to patch the source file.
    /// </summary>
    public abstract class StructuredScriptData
    {
        /// <summary>
        /// True when the currently loaded source file supports structured export.
        /// </summary>
        public abstract bool SupportsStructuredData { get; }

        /// <summary>
        /// Imports user-edited structured metadata and writes a patched source file.
        /// </summary>
        public abstract void ImportStructuredData(ScriptLocation source, ScriptLocation destination);

        /// <summary>
        /// Exports the loaded metadata to a structured file in the text collection.
        /// </summary>
        public abstract void ExportStructuredData(ScriptLocation destination);

        public virtual string TargetExtension => ".jsonl";

        public virtual IScriptCollection GetCollection(string scriptName, string folderPath)
        {
            //var collectionPath = Path.Combine(folderPath, Path.GetDirectoryName(scriptName) ?? "");
            return FolderScriptCollection.Build(folderPath, TargetExtension);
        }

        public virtual void TryExportStructuredData(ScriptLocation destination, ScriptLocation source)
        {
            ScriptLocation destinationLocation = ScriptLocation.Build(
                destination.ScriptNameWithoutExtension + TargetExtension, 
                GetCollection(destination.ScriptNameWithoutExtension, destination.ToFolderPath())
            );

            try
            {
                if (!destinationLocation.Collection.Exists(destinationLocation.ScriptName))
                    ExportStructuredData(destinationLocation);
                else
                {
                    AppLogging.Default.LogInformation($"{source.ScriptName}: structured metadata already exists; skipping it");
                }
            }
            finally
            {
                IDisposable? destinationCollection = destinationLocation.Collection as IDisposable;
                destinationCollection?.Dispose();
            }
        }

    }

}
