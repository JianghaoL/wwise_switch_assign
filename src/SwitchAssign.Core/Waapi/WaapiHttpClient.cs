using System.Text.Json;
using System.Text.Json.Nodes;

namespace SwitchAssign.Core.Waapi;

public interface IWaapiClient
{
    Task<JsonObject> CallAsync(string uri, object? args = null, object? options = null, CancellationToken ct = default);
}

public sealed class WaapiException(string uri, string message, string? errorUri = null)
    : Exception(errorUri is null ? $"[{uri}] {message}" : $"[{uri}] {errorUri}: {message}")
{
    /// <summary>调用的函数，例如 ak.wwise.core.object.get。</summary>
    public string Uri { get; } = uri;

    /// <summary>WAAPI 返回的错误类型，例如 ak.wwise.query.invalid_query、ak.wwise.invalid_arguments。</summary>
    public string? ErrorUri { get; } = errorUri;

    public string WaapiMessage { get; } = message;

    /// <summary>WAQL 查询的对象不存在（实测 2024.1：HTTP 500 + invalid_query + "Object not found"）。</summary>
    public bool IsObjectNotFound =>
        ErrorUri == "ak.wwise.query.invalid_query" && WaapiMessage.Contains("Object not found", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 走 WAAPI 的 HTTP 接口（默认 http://127.0.0.1:8090/waapi）。
/// 每次调用就是 POST 一个 {"uri","args","options"}，不需要 WAMP/WebSocket 库。
/// 限制：HTTP 不支持订阅（subscribe）。本工具只需要“调用”，不需要订阅；
/// 以后 Avalonia 想跟随 Wwise 选中变化时，再加一个 WAMP(WebSocket, 8080) 客户端实现同一个接口。
/// 注意：需要在 Wwise 的 User Preferences 里启用 WAAPI，HTTP 端口默认 8090。
/// </summary>
public sealed class WaapiHttpClient : IWaapiClient, IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    public WaapiHttpClient(int port = 8090, string host = "127.0.0.1", TimeSpan? timeout = null)
    {
        _http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(30) };
        _endpoint = new Uri($"http://{host}:{port}/waapi");
    }

    public async Task<JsonObject> CallAsync(string uri, object? args = null, object? options = null, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["uri"] = uri,
            ["args"] = ToNode(args) ?? new JsonObject(),
            ["options"] = ToNode(options) ?? new JsonObject(),
        };

        HttpResponseMessage resp;
        try
        {
            // 用 StringContent 而不是 PostAsJsonAsync：后者默认 chunked 传输、不带 Content-Length，
            // 不确定 Wwise 内置 HTTP 服务器是否接受，统一发定长请求更稳。
            using var content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
            resp = await _http.PostAsync(_endpoint, content, ct);
        }
        catch (HttpRequestException e)
        {
            throw new WaapiException(uri, $"连不上 Wwise（{_endpoint}）。确认 Wwise 已打开工程、User Preferences 里启用了 WAAPI。{e.Message}");
        }

        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            // 实测 2024.1：出错时 HTTP 500，body 为 {"uri": "<错误类型>", "message": "...", "details": {...}}
            // TODO(验证)：2025.1 是否相同
            try
            {
                if (JsonNode.Parse(text) is JsonObject err && err["message"] is not null)
                    throw new WaapiException(uri, err["message"]!.GetValue<string>(), err["uri"]?.GetValue<string>());
            }
            catch (System.Text.Json.JsonException) { /* 不是 JSON，走下面的兜底 */ }
            throw new WaapiException(uri, $"HTTP {(int)resp.StatusCode}: {text}");
        }

        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : (JsonNode.Parse(text) as JsonObject ?? new JsonObject());
    }

    private static JsonNode? ToNode(object? o) => o switch
    {
        null => null,
        JsonNode n => n.DeepClone(),
        _ => JsonSerializer.SerializeToNode(o),
    };

    public void Dispose() => _http.Dispose();
}
