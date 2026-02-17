# clrheaptrack

`clrheaptrack` is a post-processing tool designed to enhance [heaptrack](https://github.com/KDE/heaptrack) data files by resolving .NET (CLR) symbols. 

Heaptrack is an excellent tool for tracking native memory allocations, but it often struggles to resolve symbols for JIT-compiled managed code in .NET applications. `clrheaptrack` bridges this gap by attaching to the running process, inspecting the CLR runtime state, and injecting the resolved symbol information (method names, file paths, and line numbers) back into the heaptrack data file.

## Features

*   **Symbol Resolution**: Resolves instruction pointers (IPs) that heaptrack failed to identify (specifically those mapped to module index 0).
*   **CLR Integration**: Uses `Microsoft.Diagnostics.Runtime` (ClrMD) to inspect the managed heap and method tables of a live process.
*   **PDB Support**: extracts source file and line number information from PDB files if available.
*   **Zstandard Support**: Reads and writes Zstandard-compressed (`.zst`) heaptrack files directly, preserving the original format while adding new data.

## Prerequisites

*   **.NET SDK**: To build and run the application.
*   **zstd**: The `zstd` command-line utility must be installed and available in your system's PATH. This tool delegates decompression and compression to `zstdcat` and `zstd`.
*   **Linux**: The tool currently assumes a Linux environment (standard on environments where `heaptrack` is typically used).

## Installation

1.  Clone the repository.
2.  Build the project using the .NET CLI:
    ```bash
    dotnet build -c Release
    ```

## Usage

You need two things to use this tool:
1.  A heaptrack data file (e.g., `heaptrack.my_app.1234.gz` or `.zst`).
2.  The Process ID (PID) of the *running* application that generated the data. 

**Note:** The application MUST be running for `clrheaptrack` to resolve symbols, as it attaches to the process to read the JITed code information from memory.

### Command

```bash
dotnet run -- <path_to_heaptrack_zst_file> <pid>
```

Or, if running the built binary directly:

```bash
./clrheaptrack <path_to_heaptrack_zst_file> <pid>
```

### Example

```bash
dotnet run -- heaptrack.target_app.12345.zst 12345
```

### Output

The tool will generate a new file with the extension `.processed.zst` in the same directory as the input file.

Example: `heaptrack.target_app.12345.processed.zst`

You can then open this processed file with the `heaptrack_gui` to view the memory analysis with properly resolved .NET function names.

## How it Works

1.  **Scan**: The tool decompresses the input file and scans for instruction pointers (IPs) that represent unknown frames (specifically `i <addr> 0` records).
2.  **Resolve**: It attaches to the specified PID using various CLR debugging APIs. It maps the collected IPs to managed methods and looks up source information in PDBs.
3.  **Inject**: It reads the input file again, passing through known data. When it encounters the string table, it appends the new resolved strings. When it encounters the unknown IP records, it replaces them with full symbol records referencing the newly added strings.

