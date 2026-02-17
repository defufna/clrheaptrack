using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace ClrHeapTrack
{
    internal class PdbResolver : IDisposable
    {
        private Dictionary<string, MetadataReaderProvider?> _pdbReaders = new();

        public (string? file, int line) Resolve(string pdbPath, int methodToken, int ilOffset)
        {
            pdbPath = pdbPath.Replace("/X64/", "/x64/");
            if (string.IsNullOrEmpty(pdbPath) || !File.Exists(pdbPath))
                return (null, 0);

            var reader = GetReader(pdbPath);
            if (reader == null)
                return (null, 0);

            try
            {
                var handle = MetadataTokens.MethodDefinitionHandle(methodToken);
                var debugInfo = reader.GetMethodDebugInformation(handle);

                string? bestFile = null;
                int bestLine = 0;

                foreach (var sp in debugInfo.GetSequencePoints())
                {
                    if (sp.Offset > ilOffset)
                        break;

                    if (!sp.IsHidden)
                    {
                        var doc = reader.GetDocument(sp.Document);
                        if (!doc.Name.IsNil)
                        {
                            bestFile = reader.GetString(doc.Name);
                            bestLine = sp.StartLine;
                        }
                    }
                }

                return (bestFile, bestLine);
            }
            catch
            {
                return (null, 0);
            }
        }

        private MetadataReader? GetReader(string pdbPath)
        {
            if (_pdbReaders.TryGetValue(pdbPath, out var provider))
                return provider?.GetMetadataReader();

            try
            {
                var stream = File.OpenRead(pdbPath);
                provider = MetadataReaderProvider.FromPortablePdbStream(stream);
                _pdbReaders[pdbPath] = provider;
                return provider.GetMetadataReader();
            }
            catch
            {
                _pdbReaders[pdbPath] = null;
                return null;
            }
        }

        public void Dispose()
        {
            foreach (var p in _pdbReaders.Values) p?.Dispose();
        }
    }
}

