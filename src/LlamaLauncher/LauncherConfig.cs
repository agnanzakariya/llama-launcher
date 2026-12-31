using System.Text.Json;

namespace LlamaLauncher;

/// <summary>Pengaturan pengguna, disimpan di %LOCALAPPDATA%\LlamaLauncher\launcher.json.</summary>
public sealed class LauncherConfig
{
    public const int DefaultOllamaPort = 11434;
    public const int DefaultLlamaPort = 8081;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true
    };

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LlamaLauncher");
    public static string DefaultPath => Path.Combine(DataDir, "launcher.json");

    public List<string>? ModelDirs { get; set; }
    public string LlamaServer { get; set; } = "";
    public string OllamaStore { get; set; } = "";
    public string LastModel { get; set; } = "";
    public int Ctx { get; set; } = 8192;
    public int OllamaPort { get; set; } = DefaultOllamaPort;
    public int LlamaPort { get; set; } = DefaultLlamaPort;
    /// <summary>Cek versi baru di GitHub saat dibuka dan setiap 6 jam.</summary>
    public bool AutoUpdateCheck { get; set; } = true;
    /// <summary>Nama khusus per path model, untuk aplikasi yang menyimpan nama model.</summary>
    public Dictionary<string, string> Aliases { get; set; } = [];

    public static LauncherConfig Load(string path)
    {
        try { return JsonSerializer.Deserialize<LauncherConfig>(File.ReadAllText(path), Json) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    public static bool TryParsePorts(string ollama, string llama, out int ollamaPort, out int llamaPort)
    {
        llamaPort = 0;
        return int.TryParse(ollama, out ollamaPort) && int.TryParse(llama, out llamaPort)
            && ollamaPort is >= 1024 and <= 65535 && llamaPort is >= 1024 and <= 65535
            && ollamaPort != llamaPort;
    }
}
