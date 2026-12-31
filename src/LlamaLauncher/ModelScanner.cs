using System.Text;
using System.Text.Json.Nodes;

namespace LlamaLauncher;

public sealed record ModelInfo(string Name, string Path, long Size, string Source);

/// <summary>Mencari llama-server, Ollama, dan model yang bisa dijalankan.</summary>
public static class ModelScanner
{
    // Awalan arsitektur GGUF yang bukan model chat (gambar, embedding, proyektor).
    static readonly string[] NotChat =
        ["clip", "bert", "nomic-bert", "jina-bert", "qwen_image", "flux", "sd1", "sdxl", "sd3", "wan", "ltxv", "hunyuan-video"];

    static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };
    static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true };

    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static IEnumerable<string> Drives => DriveInfo.GetDrives()
        .Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name);

    static string OnPath(string exe) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
        .Where(p => p.Length > 0).Select(p => Path.Combine(p.Trim('"'), exe)).FirstOrDefault(File.Exists) ?? "";

    public static string FindLlamaServer()
    {
        if (OnPath("llama-server.exe") is { Length: > 0 } found) return found;
        return Drives.SelectMany(d => new[] { d, Path.Combine(d, "Program Files") })
            .Append(Path.Combine(Local, "Programs")).Where(Directory.Exists)
            .SelectMany(r => Directory.EnumerateDirectories(r, "llama*", Flat))
            .Select(d => Path.Combine(d, "llama-server.exe")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? "";
    }

    public static string FindOllamaExe()
    {
        if (OnPath("ollama.exe") is { Length: > 0 } found) return found;
        return Drives.SelectMany(d => new[] { Path.Combine(d, "Ollama"), Path.Combine(d, "Program Files", "Ollama") })
            .Prepend(Path.Combine(Local, "Programs", "Ollama"))
            .Select(d => Path.Combine(d, "ollama.exe")).FirstOrDefault(File.Exists) ?? "";
    }

    /// <summary>Menerima folder models itu sendiri atau folder di atasnya; "" bila bukan milik Ollama.</summary>
    public static string AsOllamaStore(string? folder) => string.IsNullOrWhiteSpace(folder) ? "" :
        new[] { folder, Path.Combine(folder, "models"), Path.Combine(folder, ".ollama", "models") }
            .FirstOrDefault(p => Directory.Exists(Path.Combine(p, "manifests"))) ?? "";

    public static string FindOllamaStore() =>
        Drives.SelectMany(d => new[] { Path.Combine(d, "Ollama"), Path.Combine(d, ".ollama"), Path.Combine(d, "ollama-models") })
            .Prepend(Path.Combine(Home, ".ollama")).Prepend(Environment.GetEnvironmentVariable("OLLAMA_MODELS") ?? "")
            .Select(AsOllamaStore).FirstOrDefault(p => p.Length > 0) ?? "";

    public static List<string> DefaultModelDirs() => Drives.Select(d => Path.Combine(d, "llm-models"))
        .Append(Path.Combine(Home, ".lmstudio", "models")).Where(Directory.Exists).ToList();

    /// <summary>Membaca general.architecture. null bila bukan GGUF, "" bila tidak diketahui.</summary>
    public static string? ReadArchitecture(string path)
    {
        try
        {
            using var r = new BinaryReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            if (r.ReadUInt32() != 0x46554747) return null; // "GGUF"
            r.ReadUInt32();
            r.ReadUInt64();
            var count = r.ReadUInt64();
            string Text()
            {
                var size = r.ReadUInt64();
                if (size > 1 << 20) throw new InvalidDataException();
                return Encoding.UTF8.GetString(r.ReadBytes((int)size));
            }
            for (ulong i = 0; i < Math.Min(count, 64); i++)
            {
                var key = Text();
                var kind = r.ReadUInt32();
                if (kind == 8)
                {
                    var value = Text();
                    if (key == "general.architecture") return value;
                    continue;
                }
                var size = kind switch { 0 or 1 or 7 => 1, 2 or 3 => 2, 4 or 5 or 6 => 4, 10 or 11 or 12 => 8, _ => 0 };
                if (size == 0) return "";
                r.BaseStream.Seek(size, SeekOrigin.Current);
            }
            return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    static bool IsChat(string path) => ReadArchitecture(path) is { } arch
        && !NotChat.Any(p => arch.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public static List<ModelInfo> ScanGguf(IEnumerable<string> folders)
    {
        var models = new Dictionary<string, ModelInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.gguf", Deep)))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.Contains("mmproj", StringComparison.OrdinalIgnoreCase)) continue;
            var size = new FileInfo(file).Length;
            if (name.Contains("-of-"))
            {
                // Model terpecah: tampilkan bagian pertama saja dengan ukuran total.
                var at = name.IndexOf("-00001-of-", StringComparison.Ordinal);
                if (at < 0) continue;
                size = Directory.EnumerateFiles(Path.GetDirectoryName(file)!, name[..at] + "-*-of-*.gguf")
                    .Sum(f => new FileInfo(f).Length);
            }
            if (IsChat(file)) models[file] = new(name, file, size, "GGUF");
        }
        return [.. models.Values];
    }

    public static List<ModelInfo> ScanOllama(string store)
    {
        var models = new List<ModelInfo>();
        var root = Path.Combine(store, "manifests");
        if (store.Length == 0 || !Directory.Exists(root)) return models;
        foreach (var file in Directory.EnumerateFiles(root, "*", Deep))
        {
            try
            {
                var layer = JsonNode.Parse(File.ReadAllText(file))?["layers"]?.AsArray()
                    .FirstOrDefault(l => (string?)l?["mediaType"] == "application/vnd.ollama.image.model");
                if ((string?)layer?["digest"] is not { } digest) continue;
                var blob = Path.Combine(store, "blobs", digest.Replace(':', '-'));
                if (!File.Exists(blob) || !IsChat(blob)) continue;
                var parts = Path.GetRelativePath(root, file).Split('\\').Skip(1).ToList();
                if (parts.Count > 2 && parts[0] == "library") parts.RemoveAt(0);
                models.Add(new(string.Join('/', parts.SkipLast(1)) + ":" + parts[^1], blob, new FileInfo(blob).Length, "Ollama"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException
                or System.Text.Json.JsonException or InvalidOperationException) { }
        }
        return models;
    }
}
