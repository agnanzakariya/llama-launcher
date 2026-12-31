using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LlamaLauncher;

/// <summary>Menerima API Ollama dan meneruskannya ke llama-server (format OpenAI).</summary>
public sealed class OllamaBridge(string upstream)
{
    static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    static readonly Dictionary<string, string> Options = new()
    {
        ["num_predict"] = "max_tokens", ["temperature"] = "temperature", ["top_p"] = "top_p", ["top_k"] = "top_k",
        ["min_p"] = "min_p", ["seed"] = "seed", ["stop"] = "stop", ["repeat_penalty"] = "repeat_penalty"
    };

    public static async Task<WebApplication> StartAsync(int port, string upstream)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(IPAddress.Loopback, port);
            o.Limits.MaxRequestBodySize = null;
        });
        var app = builder.Build();
        app.Run(new OllamaBridge(upstream).HandleAsync);
        try { await app.StartAsync().ConfigureAwait(false); }
        catch { await app.DisposeAsync().ConfigureAwait(false); throw; }
        return app;
    }

    static string Now => DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ");
    static bool IsLocal(string host) => host is "127.0.0.1" or "localhost";

    async Task HandleAsync(HttpContext c)
    {
        // Tolak halaman web asing yang mencoba memakai server lokal ini.
        var origin = c.Request.Headers.Origin.ToString();
        if (!IsLocal(c.Request.Host.Host) ||
            (origin.Length > 0 && !(Uri.TryCreate(origin, UriKind.Absolute, out var o) && IsLocal(o.Host))))
        {
            await Json(c, new JsonObject { ["error"] = "forbidden" }, 403);
            return;
        }
        try { await Route(c); }
        catch (OperationCanceledException) when (c.RequestAborted.IsCancellationRequested) { }
        catch (Exception e)
        {
            var error = new JsonObject { ["error"] = e.Message };
            if (c.Response.HasStarted) await Line(c, error);
            else await Json(c, error, e is UpstreamException u ? u.Status : e is System.Text.Json.JsonException ? 400 : 502);
        }
    }

    async Task Route(HttpContext c)
    {
        var path = c.Request.Path.Value ?? "/";
        if (path.StartsWith("/v1/")) { await Relay(c); return; }
        var read = HttpMethods.IsGet(c.Request.Method) || HttpMethods.IsHead(c.Request.Method);
        switch (path)
        {
            case "/" when read: await c.Response.WriteAsync("Ollama is running"); break;
            case "/api/version" when read: await Json(c, new JsonObject { ["version"] = "0.12.0" }); break;
            case "/api/tags" or "/api/ps" when read:
                await Json(c, new JsonObject { ["models"] = new JsonArray(await ModelEntry(c.RequestAborted)) });
                break;
            case "/api/show" when !read:
                await Json(c, new JsonObject
                {
                    ["modelfile"] = "", ["parameters"] = "", ["template"] = "", ["details"] = Details(),
                    ["model_info"] = new JsonObject(), ["capabilities"] = new JsonArray("completion", "tools")
                });
                break;
            case "/api/chat" when !read:
                var chat = await Body(c);
                await Generate(c, chat, ConvertMessages(chat["messages"] as JsonArray ?? []), true);
                break;
            case "/api/generate" when !read:
                var req = await Body(c);
                var messages = new JsonArray();
                if ((string?)req["system"] is { Length: > 0 } system)
                    messages.Add(new JsonObject { ["role"] = "system", ["content"] = system });
                if ((string?)req["prompt"] is { Length: > 0 } prompt)
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt, ["images"] = req["images"]?.DeepClone() });
                else messages.Clear();
                await Generate(c, req, ConvertMessages(messages), false);
                break;
            default: await Json(c, new JsonObject { ["error"] = "not found" }, 404); break;
        }
    }

    static async Task<JsonObject> Body(HttpContext c) =>
        await JsonNode.ParseAsync(c.Request.Body, cancellationToken: c.RequestAborted) as JsonObject ?? [];

    static Task Json(HttpContext c, JsonNode node, int status = 200)
    {
        c.Response.StatusCode = status;
        c.Response.ContentType = "application/json";
        return c.Response.WriteAsync(node.ToJsonString());
    }

    static async Task Line(HttpContext c, JsonNode node)
    {
        await c.Response.WriteAsync(node.ToJsonString() + "\n", c.RequestAborted);
        await c.Response.Body.FlushAsync(c.RequestAborted);
    }

    static JsonObject Details() => new()
    {
        ["format"] = "gguf", ["family"] = "llama", ["families"] = new JsonArray("llama"),
        ["parameter_size"] = "", ["quantization_level"] = ""
    };

    async Task<string> ModelName(CancellationToken ct) =>
        (string)JsonNode.Parse(await Http.GetStringAsync(upstream + "/v1/models", ct))!["data"]![0]!["id"]!;

    async Task<JsonNode> ModelEntry(CancellationToken ct)
    {
        var name = await ModelName(ct);
        return new JsonObject
        {
            ["name"] = name, ["model"] = name, ["modified_at"] = Now, ["size"] = 0,
            ["digest"] = new string('0', 64), ["details"] = Details()
        };
    }

    async Task Relay(HttpContext c)
    {
        using var msg = new HttpRequestMessage(new(c.Request.Method), upstream + c.Request.Path + c.Request.QueryString);
        if (HttpMethods.IsPost(c.Request.Method))
        {
            msg.Content = new StreamContent(c.Request.Body);
            msg.Content.Headers.TryAddWithoutValidation("Content-Type", c.Request.ContentType ?? "application/json");
        }
        using var res = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, c.RequestAborted);
        c.Response.StatusCode = (int)res.StatusCode;
        c.Response.ContentType = res.Content.Headers.ContentType?.ToString() ?? "application/json";
        await using var body = await res.Content.ReadAsStreamAsync(c.RequestAborted);
        var buffer = new byte[16384];
        for (int n; (n = await body.ReadAsync(buffer, c.RequestAborted)) > 0;)
        {
            await c.Response.Body.WriteAsync(buffer.AsMemory(0, n), c.RequestAborted);
            await c.Response.Body.FlushAsync(c.RequestAborted);
        }
    }

    static JsonArray ConvertMessages(JsonArray messages)
    {
        var result = new JsonArray();
        var pending = new Queue<string>();
        for (var i = 0; i < messages.Count; i++)
        {
            if (messages[i]?.DeepClone() is not JsonObject m) continue;
            var images = m["images"] as JsonArray;
            m.Remove("images");
            if (images is { Count: > 0 })
            {
                var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = (string?)m["content"] ?? "" });
                foreach (var image in images)
                    content.Add(new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = "data:image/png;base64," + (string?)image }
                    });
                m["content"] = content;
            }
            if (m["tool_calls"] is JsonArray { Count: > 0 } calls)
            {
                pending.Clear();
                var converted = new JsonArray();
                foreach (var call in calls)
                {
                    var f = call!["function"]!;
                    var id = (string?)call["id"] ?? $"call_{i}_{converted.Count}";
                    var args = f["arguments"];
                    pending.Enqueue(id);
                    converted.Add(new JsonObject
                    {
                        ["id"] = id, ["type"] = "function",
                        ["function"] = new JsonObject
                        {
                            ["name"] = (string?)f["name"],
                            // Ollama mengirim objek, OpenAI meminta teks JSON.
                            ["arguments"] = args is JsonValue v && v.TryGetValue<string>(out var s) ? s : args?.ToJsonString() ?? "{}"
                        }
                    });
                }
                m["tool_calls"] = converted;
            }
            if ((string?)m["role"] == "tool" && m["tool_call_id"] is null && pending.Count > 0)
                m["tool_call_id"] = pending.Dequeue();
            result.Add(m);
        }
        return result;
    }

    static JsonObject ToOpenAi(JsonObject req, string model, JsonArray messages, bool stream)
    {
        var body = new JsonObject { ["model"] = model, ["messages"] = messages, ["stream"] = stream };
        foreach (var (from, to) in Options)
            if (req["options"]?[from] is { } value) body[to] = value.DeepClone();
        if (req["tools"] is JsonArray { Count: > 0 } tools) body["tools"] = tools.DeepClone();
        if (req["format"] is JsonObject schema)
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "out", ["schema"] = schema.DeepClone() }
            };
        else if (req["format"] is JsonValue f && f.TryGetValue<string>(out var text) && text == "json")
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        if (stream) body["stream_options"] = new JsonObject { ["include_usage"] = true };
        return body;
    }

    static JsonArray OllamaCalls(IEnumerable<(string Name, string Args)> calls) => new(calls.Select(x => (JsonNode)new JsonObject
    {
        ["function"] = new JsonObject
        {
            ["name"] = x.Name,
            ["arguments"] = JsonNode.Parse(string.IsNullOrWhiteSpace(x.Args) ? "{}" : x.Args)
        }
    }).ToArray());

    async Task Generate(HttpContext c, JsonObject req, JsonArray messages, bool chat)
    {
        var ct = c.RequestAborted;
        var model = (string?)req["model"] is { Length: > 0 } given ? given : await ModelName(ct);

        JsonObject Piece(string text, JsonArray? calls = null)
        {
            var piece = new JsonObject { ["model"] = model, ["created_at"] = Now, ["done"] = false };
            if (!chat) { piece["response"] = text; return piece; }
            var message = new JsonObject { ["role"] = "assistant", ["content"] = text };
            if (calls is { Count: > 0 }) message["tool_calls"] = calls;
            piece["message"] = message;
            return piece;
        }
        JsonObject Done(JsonObject piece, string reason, JsonNode? usage)
        {
            piece["done"] = true;
            piece["done_reason"] = reason;
            foreach (var key in new[] { "total_duration", "load_duration", "prompt_eval_duration", "eval_duration" }) piece[key] = 0;
            piece["prompt_eval_count"] = (int?)usage?["prompt_tokens"] ?? 0;
            piece["eval_count"] = (int?)usage?["completion_tokens"] ?? 0;
            return piece;
        }

        if (messages.Count == 0) { await Json(c, Done(Piece(""), "load", null)); return; }

        var stream = (bool?)req["stream"] ?? true;
        using var msg = new HttpRequestMessage(HttpMethod.Post, upstream + "/v1/chat/completions")
        {
            Content = new StringContent(ToOpenAi(req, model, messages, stream).ToJsonString(), Encoding.UTF8, "application/json")
        };
        using var res = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode)
            throw new UpstreamException((int)res.StatusCode, await res.Content.ReadAsStringAsync(ct));

        if (!stream)
        {
            var body = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!;
            var choice = body["choices"]![0]!;
            var found = (choice["message"]!["tool_calls"] as JsonArray ?? [])
                .Select(t => ((string)t!["function"]!["name"]!, (string?)t["function"]!["arguments"] ?? ""));
            await Json(c, Done(Piece((string?)choice["message"]!["content"] ?? "", OllamaCalls(found)),
                (string?)choice["finish_reason"] == "length" ? "length" : "stop", body["usage"]));
            return;
        }

        c.Response.ContentType = "application/x-ndjson";
        var tools = new SortedDictionary<int, (string Name, string Args)>();
        var reason = "stop";
        JsonNode? usage = null;
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data: ") || line == "data: [DONE]") continue;
            var data = JsonNode.Parse(line[6..])!;
            if (data["error"] is { } error) throw new UpstreamException(502, error.ToJsonString());
            usage = data["usage"] ?? usage;
            foreach (var choice in data["choices"] as JsonArray ?? [])
            {
                var delta = choice!["delta"];
                if ((string?)delta?["content"] is { Length: > 0 } text) await Line(c, Piece(text));
                foreach (var t in delta?["tool_calls"] as JsonArray ?? [])
                {
                    var index = (int?)t!["index"] ?? 0;
                    var (name, args) = tools.GetValueOrDefault(index, ("", ""));
                    tools[index] = (name + (string?)t["function"]?["name"], args + (string?)t["function"]?["arguments"]);
                }
                if ((string?)choice["finish_reason"] == "length") reason = "length";
            }
        }
        if (tools.Count > 0) await Line(c, Piece("", OllamaCalls(tools.Values)));
        await Line(c, Done(Piece(""), reason, usage));
    }

    sealed class UpstreamException(int status, string message) : Exception(message) { public int Status => status; }
}
