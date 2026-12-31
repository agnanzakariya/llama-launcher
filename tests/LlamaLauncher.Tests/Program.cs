// Uji tanpa paket tambahan: dotnet run --project tests/LlamaLauncher.Tests
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using LlamaLauncher;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "GAGAL ") + name); if (!ok) failed++; }
int FreePort() { using var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); return ((IPEndPoint)l.LocalEndpoint).Port; }

var tmp = Directory.CreateTempSubdirectory("llama-launcher-test").FullName;
try
{
    void Gguf(string path, string arch)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        void Text(string s) { var b = Encoding.UTF8.GetBytes(s); w.Write((ulong)b.Length); w.Write(b); }
        w.Write("GGUF"u8); w.Write(3u); w.Write(0ul); w.Write(2ul);
        Text("general.quantization_version"); w.Write(4u); w.Write(2u);
        Text("general.architecture"); w.Write(8u); Text(arch);
    }

    // Pemindai
    var dir = Path.Combine(tmp, "gguf");
    Gguf(Path.Combine(dir, "a", "chat.gguf"), "qwen3vl");
    Gguf(Path.Combine(dir, "a", "mmproj-chat.gguf"), "clip");
    Gguf(Path.Combine(dir, "gambar.gguf"), "qwen_image21");
    Gguf(Path.Combine(dir, "embed.gguf"), "nomic-bert");
    Gguf(Path.Combine(dir, "besar-00001-of-00002.gguf"), "llama");
    Gguf(Path.Combine(dir, "besar-00002-of-00002.gguf"), "llama");
    File.WriteAllText(Path.Combine(dir, "rusak.gguf"), "bukan model");
    var found = ModelScanner.ScanGguf([dir, Path.Combine(tmp, "tidak-ada")]);
    Check("hanya model chat yang tampil", found.Select(m => m.Name).Order().SequenceEqual(["besar-00001-of-00002", "chat"]));
    Check("ukuran model terpecah dijumlah", found.Single(m => m.Name.StartsWith("besar")).Size == 2 * found.Single(m => m.Name == "chat").Size - 4);

    var store = Path.Combine(tmp, ".ollama", "models");
    Gguf(Path.Combine(store, "blobs", "sha256-abc"), "llama");
    foreach (var (path, digest) in new[] { ("library/tes/4b", "abc"), ("orang/model/latest", "abc"), ("library/hilang/x", "zzz") })
    {
        var file = Path.Combine(store, "manifests", "registry.ollama.ai", path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $$"""{"layers":[{"mediaType":"application/vnd.ollama.image.model","digest":"sha256:{{digest}}"}]}""");
    }
    Check("path Ollama dikenali dari folder induk", ModelScanner.AsOllamaStore(tmp) == store && ModelScanner.AsOllamaStore(dir) == "");
    Check("model Ollama terbaca", ModelScanner.ScanOllama(store).Select(m => m.Name).Order().SequenceEqual(["orang/model:latest", "tes:4b"]));

    // Pengaturan
    Check("port valid", LauncherConfig.TryParsePorts("11434", "8081", out _, out _));
    Check("port salah ditolak", new[] { ("abc", "8081"), ("80", "8081"), ("70000", "8081"), ("8081", "8081"), ("", "8081") }
        .All(p => !LauncherConfig.TryParsePorts(p.Item1, p.Item2, out _, out _)));
    var cfg = Path.Combine(tmp, "data", "launcher.json");
    new LauncherConfig { OllamaPort = 21500, LastModel = "x", AutoUpdateCheck = false, Aliases = { ["x"] = "y" } }.Save(cfg);
    var back = LauncherConfig.Load(cfg);
    Check("pengaturan tersimpan", back.OllamaPort == 21500 && back.LastModel == "x" && back.Aliases["x"] == "y" && !back.AutoUpdateCheck);
    File.WriteAllText(cfg, """{"ollama_port":21500}""");
    Check("cek update otomatis menyala secara bawaan", LauncherConfig.Load(cfg).AutoUpdateCheck);
    File.WriteAllText(cfg, "{rusak");
    Check("pengaturan rusak kembali ke bawaan", LauncherConfig.Load(cfg).OllamaPort == 11434);

    // Jembatan dengan llama-server tiruan
    int up = FreePort(), port = FreePort();
    JsonNode? sent = null;
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, up));
    await using var fake = builder.Build();
    fake.Run(async c =>
    {
        if (c.Request.Path == "/v1/models") { await c.Response.WriteAsync("""{"data":[{"id":"tiruan"}]}"""); return; }
        sent = await JsonNode.ParseAsync(c.Request.Body);
        var last = sent!["messages"]!.AsArray()[^1]!["content"]?.ToString();
        if (last == "error") { c.Response.StatusCode = 400; await c.Response.WriteAsync("konteks penuh"); return; }
        if ((bool?)sent["stream"] != true)
        {
            await c.Response.WriteAsync("""{"choices":[{"finish_reason":"length","message":{"content":"Halo"}}],"usage":{"prompt_tokens":3,"completion_tokens":2}}""");
            return;
        }
        var lines = last == "alat"
            ? new[] { """{"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"name":"cuaca","arguments":"{\"kota\":"}}]}}]}""",
                      """{"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"Jakarta\"}"}}]}}]}""" }
            : ["""{"choices":[{"delta":{"content":"Ha"}}]}""", """{"choices":[{"delta":{"content":"lo"},"finish_reason":"stop"}]}"""];
        foreach (var l in lines.Append("""{"choices":[],"usage":{"prompt_tokens":3,"completion_tokens":2}}""").Append("[DONE]"))
            await c.Response.WriteAsync($"data: {l}\n\n");
    });
    await fake.StartAsync();
    await using var bridge = await OllamaBridge.StartAsync(port, $"http://127.0.0.1:{up}");
    using var http = new HttpClient { BaseAddress = new($"http://127.0.0.1:{port}") };
    async Task<(int Status, string Text)> Post(string path, string body)
    {
        using var r = await http.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));
        return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
    }
    JsonNode[] Lines(string t) => t.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToArray();

    Check("GET /", await http.GetStringAsync("/") == "Ollama is running");
    Check("api/tags", (string?)JsonNode.Parse(await http.GetStringAsync("/api/tags"))!["models"]![0]!["name"] == "tiruan");
    var once = JsonNode.Parse((await Post("/api/chat", """{"model":"m","stream":false,"options":{"num_predict":5},"messages":[{"role":"user","content":"hai"}]}""")).Text)!;
    Check("chat tanpa stream", (string?)once["message"]!["content"] == "Halo" && (string?)once["done_reason"] == "length" && (int?)once["eval_count"] == 2);
    Check("num_predict jadi max_tokens", (int?)sent!["max_tokens"] == 5);
    var stream = Lines((await Post("/api/chat", """{"messages":[{"role":"user","content":"hai"}]}""")).Text);
    Check("chat stream", string.Concat(stream.Select(l => (string?)l["message"]!["content"])) == "Halo" && (bool)stream[^1]["done"]! && (int?)stream[^1]["eval_count"] == 2);
    var gen = Lines((await Post("/api/generate", """{"prompt":"hai","system":"s"}""")).Text);
    Check("generate stream", string.Concat(gen.Select(l => (string?)l["response"])) == "Halo" && sent!["messages"]!.AsArray().Count == 2);
    Check("generate kosong hanya memuat model", (string?)JsonNode.Parse((await Post("/api/generate", "{}")).Text)!["done_reason"] == "load");
    var tool = Lines((await Post("/api/chat", """{"messages":[{"role":"user","content":"alat"}]}""")).Text);
    Check("tool call digabung", (string?)tool[0]["message"]!["tool_calls"]![0]!["function"]!["arguments"]!["kota"] == "Jakarta");
    await Post("/api/chat", """{"messages":[{"role":"assistant","content":"","tool_calls":[{"function":{"name":"f","arguments":{"a":1}}}]},{"role":"tool","content":"ok"}]}""");
    Check("riwayat tool call dikonversi", (string?)sent!["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"] == """{"a":1}"""
        && (string?)sent["messages"]![1]!["tool_call_id"] == "call_0_0");
    Check("error diteruskan", await Post("/api/chat", """{"messages":[{"role":"user","content":"error"}]}""") is { Status: 400 } err && err.Text.Contains("konteks penuh"));
    Check("JSON rusak ditolak", (await Post("/api/chat", "{x")).Status == 400);
    Check("alamat tak dikenal 404", (await Post("/api/pull", "{}")).Status == 404);
    Check("/v1 diteruskan", (await Post("/v1/chat/completions", """{"messages":[{"role":"user","content":"hai"}]}""")).Text.Contains("completion_tokens"));
    using var evil = new HttpRequestMessage(HttpMethod.Get, "/api/tags") { Headers = { { "Origin", "https://contoh.com" } } };
    Check("situs asing ditolak", (int)(await http.SendAsync(evil)).StatusCode == 403);

    // Update
    const string rel = "https://github.com/agnanzakariya/llama-launcher/releases/download/v1.2.0/LlamaLauncher-Setup-1.2.0";
    JsonNode Release(string tag, string url, string digest) => JsonNode.Parse(
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"LlamaLauncher-Setup-1.2.0.exe","browser_download_url":"{{url}}.exe","digest":"{{digest}}"},{"name":"LlamaLauncher-Setup-1.2.0-SelfContained.exe","browser_download_url":"{{url}}-SelfContained.exe","digest":"{{digest}}"}]}""")!;
    var now = new Version(1, 1, 9);
    Check("rilis baru ditemukan", Updater.Parse(Release("v1.2.0", rel, "sha256:ab"), now, false) is { SetupUrl: rel + ".exe", Sha256: "ab" } u1 && u1.Version == new Version(1, 2, 0));
    Check("varian SelfContained dipertahankan", Updater.Parse(Release("v1.2.0", rel, "sha256:ab"), now, true)?.SetupUrl == rel + "-SelfContained.exe");
    Check("versi sama atau lama diabaikan", Updater.Parse(Release("v1.1.9", rel, "sha256:ab"), now, false) is null
        && Updater.Parse(Release("v1.1.10", rel, "sha256:ab"), new(1, 2, 0), false) is null && Updater.Parse(Release("aneh", rel, ""), now, false) is null);
    Check("unduhan dari tempat lain atau tanpa checksum ditolak", Updater.Parse(Release("v1.2.0", "https://contoh.com/x", "sha256:ab"), now, false) is { SetupUrl: null }
        && Updater.Parse(Release("v1.2.0", rel, ""), now, false) is { SetupUrl: null });
    var fileUrl = $"http://127.0.0.1:{up}/v1/models";
    var good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await new HttpClient().GetByteArrayAsync(fileUrl)));
    Check("installer dengan checksum benar diterima", File.Exists(await Updater.DownloadAsync(fileUrl, good, Path.Combine(tmp, "up"))));
    var rejected = false;
    try { await Updater.DownloadAsync(fileUrl, new string('0', 64), Path.Combine(tmp, "up")); } catch (InvalidDataException) { rejected = true; }
    Check("installer dengan checksum salah dibuang", rejected && !File.Exists(Path.Combine(tmp, "up", "models")));

    // Runner
    var runner = new ServerRunner(Path.Combine(tmp, "log", "s.log"));
    await runner.StartAsync("tidak-ada.exe", "m", "m", 4096, FreePort(), port);
    Check("port terpakai dilaporkan", runner.State == RunState.Failed && runner.Error.Contains($"{port}"));
    await runner.StartAsync("tidak-ada.exe", "m", "m", 4096, FreePort(), FreePort());
    Check("llama-server hilang dilaporkan", runner.State == RunState.Failed && runner.Error.Contains("Could not start"));
    await runner.StartAsync(Path.Combine(Environment.SystemDirectory, "where.exe"), "m", "m", 4096, FreePort(), FreePort());
    for (var i = 0; i < 50 && runner.State == RunState.Loading; i++) await Task.Delay(100);
    Check("llama-server berhenti sendiri dilaporkan", runner.State == RunState.Failed && runner.Error.Contains("code"));
}
finally { Directory.Delete(tmp, true); }
Console.WriteLine(failed == 0 ? "SEMUA LOLOS" : $"{failed} GAGAL");
return failed == 0 ? 0 : 1;
