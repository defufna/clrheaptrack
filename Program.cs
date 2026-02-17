using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using Microsoft.Diagnostics.Runtime;

namespace ClrHeapTrack
{
    internal class Program
    {
        static void Main(string[] args)
        {
            if (args.Length == 0) // Debugging
            {
                args = new string[] { "../../../data/heaptrack.zst", "28182" };
            }

            if (args.Length < 1)
            {
                Console.WriteLine("Usage: clrheaptrack <heaptrack_zst_file> <pid>");
                return;
            }

            string inputFile = args[0];
            string outputFile = Path.ChangeExtension(inputFile, ".processed.zst");

            Console.WriteLine($"Processing {inputFile} -> {outputFile}");

			// 1. Extract PID
			int.TryParse(args[1], out int pid);

			// 2. Scan for IPs
			Console.WriteLine("Scanning for unmapped IPs...");
			var ips = ScanForIps(inputFile);
			Console.WriteLine($"Found {ips.Count} unique IPs.");

			// 3. Resolve Symbols
			Console.WriteLine("Attaching to process to resolve symbols...");

			var stringMap = new StringMap();
			var resolved = ResolveSymbols(pid, ips, stringMap);
			Console.WriteLine($"Resolved {resolved.Count} symbols.");

			// 4. Inject
			Console.WriteLine("Injecting symbols into new ZST file...");
			InjectSymbols(inputFile, outputFile, resolved, stringMap);
			Console.WriteLine("Done.");

        }

        static HashSet<ulong> ScanForIps(string inputFile)
        {
            var ips = new HashSet<ulong>();

            var psi = new ProcessStartInfo("zstdcat", $"\"{inputFile}\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) throw new Exception("Failed to start zstdcat process");

            using var reader = proc.StandardOutput;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                // i address module_index we are looking for module_index == 0
                if (line.StartsWith("i "))
                {
                    var parts = line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 3 && parts[2] == "0" && ulong.TryParse(parts[1], NumberStyles.HexNumber, null, out ulong ip))
                    {
                        ips.Add(ip);
                    }
                }
            }
            
            proc.WaitForExit();
            return ips;
        }
		
		private class MappedString
		{
			public int Id { get; set; }
            public string Value { get; set; } = string.Empty;

            public static implicit operator string(MappedString ms) => ms.Value;
            
		}
		
		private class StringMap
		{
			private Dictionary<int, string> map = new();
			private int maxId = 1;

            public int Count => map.Count;

			public MappedString Add(string s)
			{
				var result = new MappedString { Id = maxId++, Value = s };
				map.Add(result.Id, result.Value);
				return result;
			}

			public void Inject(StreamWriter writer)
			{
				for(int i = 1; i < maxId; i++)
                {
                    string mapped = map[i];
                    writer.WriteLine($"s {mapped.Length:x} {mapped}");
                }
			}
		}

		private class SymbolInfo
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

        static Dictionary<ulong, SymbolInfo> ResolveSymbols(int pid, HashSet<ulong> ips, StringMap stringMap)
        {
            var map = new Dictionary<ulong, SymbolInfo>();
            DataTarget? target = null;
            try
            {
                target = DataTarget.AttachToProcess(pid, false);
                // User modification: Length check instead of Count
                if (target.ClrVersions.Length == 0)
                {
                    Console.WriteLine("No CLR runtime found in process.");
                    return map;
                }

                var runtime = target.ClrVersions[0].CreateRuntime();
                using var resolver = new PdbResolver();

                foreach (var ip in ips)
                {
                    var method = runtime.GetMethodByInstructionPointer(ip);
                    if (method != null)
                    {
                        string? file = null;
                        int line = 0;
                        
                        var pdbPath = method.Type?.Module?.Pdb?.Path;
                        if (!string.IsNullOrEmpty(pdbPath))
                        {
                            int ilOffset = method.GetILOffset(ip);
                            (file, line) = resolver.Resolve(pdbPath, (int)method.MetadataToken, ilOffset);
                        }

                        map[ip] = SymbolInfo.Create(stringMap, method.Type?.Module?.AssemblyName, method.Signature, file, line);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning during symbol resolution: {ex.Message}");
            }
            finally
            {
                target?.Dispose();
            }
            return map;
        }

        static void InjectSymbols(string inputFile, string outputFile, Dictionary<ulong, SymbolInfo> resolved, StringMap stringMap)
        {
            // Read with zstdcat
            var psiRead = new ProcessStartInfo("zstdcat", $"\"{inputFile}\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var procRead = Process.Start(psiRead);
            if (procRead == null) throw new Exception("Failed to start zstdcat reader");

            // Write with zstd
            // -o specifies output, input comes from stdin
            var psiWrite = new ProcessStartInfo("zstd", $"-f -o \"{outputFile}\"")
            {
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var procWrite = Process.Start(psiWrite);
            if (procWrite == null) throw new Exception("Failed to start zstd writer");

            int offset = stringMap.Count;

            using (var reader = procRead.StandardOutput)
            using (var writer = procWrite.StandardInput)
            {
                bool injected = false;
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("s") && !injected)
                    {
                        injected = true;
                        stringMap.Inject(writer);
                    }
                    if (line.StartsWith("i"))
                    {
                        string[] parts = line.Split(" ", StringSplitOptions.TrimEntries);

                        if(parts.Length == 3 && parts[2] == "0" )
                        {
                            if(ulong.TryParse(parts[1], NumberStyles.HexNumber, null, out ulong address) && resolved.TryGetValue(address, out var symbol))
                            {
                                line = symbol.ToString(address);
                            }
                        }
                        else if(parts.Length > 2)
                        {
                            for(int i = 2; i < parts.Length; i++)
                            {

                                if(parts.Length >= 5)
                                {

                                }
                                if(!int.TryParse(parts[i], NumberStyles.HexNumber, null, out int id) || ((i > 2) && ((i + 1) % 3) == 0)) // i == 5 is line number, don't offset it
                                {
                                    continue;
                                }

                                parts[i] = (id + offset).ToString("x");
                            }
                            line = string.Join(" ", parts);
                        }
                    }
                    if(line.StartsWith("m"))
                    {
                        // m <size> <modulePath> <baseAddress> [<vaddr> <memsz> ...]
                        // We should offset module path
                        string[] parts = line.Split(" ", StringSplitOptions.TrimEntries);
                        if(parts.Length >= 3)
                        {
                            string modulePath = parts[2];
                            if(int.TryParse(modulePath, NumberStyles.HexNumber, null,  out int id))
                            {
                                parts[2] = (id + offset).ToString("x");
                                line = string.Join(" ", parts);
                            }
                        }
                    }

                    writer.WriteLine(line);
                }
            }

            procRead.WaitForExit();
            procWrite.WaitForExit();
        }

        private class PdbResolver : IDisposable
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
}
