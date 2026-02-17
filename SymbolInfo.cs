using System.Text;

namespace ClrHeapTrack
{
    internal class SymbolInfo
    {
        public MappedString? Module { get; set; }
        public MappedString? Name { get; set; }
        public MappedString? File { get; set; }
        public int Line { get; set; }

        public static SymbolInfo Create(StringMap map, string? module, string? name, string? file, int line)
        {
            MappedString? mappedModule = string.IsNullOrEmpty(module) ? null : map.Add(module);
            MappedString? mappedName = string.IsNullOrEmpty(name) ? null : map.Add(name);
            MappedString? mappedFile = string.IsNullOrEmpty(file) ? null : map.Add(file);
            return new SymbolInfo { Module = mappedModule, Name = mappedName, File = mappedFile, Line = line };
        }

        public string ToString(ulong address)
        {
            StringBuilder sb = new();

            void Append(MappedString? m)
            {
                if (m == null)
                    sb.Append(" 0");
                else
                    sb.Append($" {m.Id:x}");
            }

            sb.Append($"i {address:x}");
            Append(Module);
            Append(Name);
            Append(File);

            if (Line > 0)
                sb.Append($" {Line}");

            return sb.ToString();
        }
    }
}

