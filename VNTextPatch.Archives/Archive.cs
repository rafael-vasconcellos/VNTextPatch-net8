//ArchiveCollection
namespace VNTextPatch.Archives
{
    public class Archive
    {
        private IArchive _archive;
        public Archive(string filePath, string? encriptionKey)
        {
            if (string.IsNullOrEmpty(filePath)) throw new InvalidOperationException("Archive file path is empty.");
            else if (!File.Exists(filePath)) throw new InvalidOperationException($"{filePath} doesn't exists");
            _archive = ArchiveCollection.GetArchive(Path.GetExtension(filePath));
            _archive.Load(filePath, encriptionKey);
        }
        public void UnpackLocal(string? outputPath, string? pathToExtract)
        {
            _archive.Extract(outputPath ?? "output", pathToExtract);
        }
        public void ListFiles(bool recursive = false)
        {
            var files = _archive.ListFiles(recursive);
            foreach (string file in files)
            {
                Console.WriteLine(file);
            }
        }
        public static void PackLocal(string pathToPack, string outputPath, string? version = null, string? encriptionKey = null)
        {
            var archive = ArchiveCollection.GetArchive(Path.GetExtension(outputPath));
            archive.Pack(pathToPack, outputPath, version, encriptionKey);
        }
    }
}