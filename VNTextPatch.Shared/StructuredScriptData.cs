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
            return new FolderScriptCollection(folderPath, TargetExtension);
        }

        public virtual void TryExportStructuredData(ScriptLocation destination, ScriptLocation source)
        {
            ScriptLocation destinationLocation = ScriptLocation.Build(
                destination.ScriptNameWithoutExtension + TargetExtension, 
                GetCollection(destination.ScriptNameWithoutExtension, destination.ToFolderPath())
            );

            string structuredPath = destinationLocation.ToFilePath();
            bool needsExport = !File.Exists(structuredPath) ||
                               new FileInfo(structuredPath).Length == 0;

            if (needsExport)
            {
                ExportStructuredData(destinationLocation);
                AppLogging.Default.LogInformation($"{source.ScriptName} -> {destinationLocation.ScriptName}: structured metadata");
            }
            else
            {
                AppLogging.Default.LogInformation($"{source.ScriptName}: structured metadata already exists; keeping it");
            }

            IDisposable? destinationCollection = destinationLocation.Collection as IDisposable;
            destinationCollection?.Dispose();
        }

    }

}
