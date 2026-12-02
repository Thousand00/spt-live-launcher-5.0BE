using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SptLauncher;

/// <summary>
/// SPT 服务端 launcher/v2 接口封装。
///
/// 5.0 BE 适配要点（对照 SP-Tushonka/server-csharp 与本地 SPT.Server.dll 反编译）：
///  · 路由与 4.1 相同，仍是 /launcher/v2/{ping,version,eft-version,profiles,profile,types,login,register,remove,wipe}；
///  · /profiles 多了 hideProfiles 字段，隐藏模式下服务端返回空列表，必须改用登录名登录；
///  · /version 返回 SPT 版本（形如 5.0.0），/eft-version 返回 compatibleTarkovVersion（1.3.5.1.48982）；
///  · 请求体仍是 zlib 压缩的 JSON，响应体可能是 zlib 也可能是明文。
/// </summary>
public sealed class SptApi : IDisposable
{
    private static readonly TimeSpan Fast = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(60);

    private HttpClient _client;

    public string Address { get; private set; }

    /// <summary>服务器兼容的 EFT 版本，如 1.3.5.1.48982；取不到时为 null。</summary>
    public string? EftVersion { get; private set; }

    /// <summary>服务器是否隐藏了账号列表（5.0 隐身模式）。</summary>
    public bool HideProfiles { get; private set; }

    /// <summary>最近一次 /profiles 的结果（含 HideProfiles 标志）。</summary>
    public SptProfilesResponse Profiles { get; private set; } = new() { Response = [] };

    public SptApi(string address)
    {
        Address = SptHttp.Normalize(address);
        if (string.IsNullOrWhiteSpace(Address) || !Address.Contains(':'))
            throw new SptApiException(Loc.T("errServerAddress"));

        _client = SptHttp.CreateClient(Address);
    }

    /// <summary>地址变更后重建 HttpClient。</summary>
    public void SetAddress(string address)
    {
        var normalized = SptHttp.Normalize(address);
        if (normalized == Address) return;

        Address = normalized;
        _client.Dispose();
        _client = SptHttp.CreateClient(Address);
    }

    public void SetBaseAddress(string address) => SetAddress(address);

    // ------------------------------------------------------------------ 基础设施

    private static HttpRequestMessage Build(HttpMethod method, string path, object? body, TimeSpan? timeout)
    {
        var uri = new Uri(path.TrimStart('/'), UriKind.Relative);
        var request = new HttpRequestMessage(method, uri);

        if (body is not null)
        {
            var json = JsonSerializer.Serialize(body, SptHttp.Json);
            var payload = SptHttp.Deflate(json);
            request.Content = new ByteArrayContent(payload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request.Content.Headers.ContentEncoding.Add("zlib");
        }

        if (timeout is { } t) request.Options.Set(TimeoutOption, t);
        return request;
    }

    private static readonly HttpRequestOptionsKey<TimeSpan> TimeoutOption = new("SptLiveLauncher.Timeout");

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // HttpClient.Timeout 是全局的；这里给慢请求（服务器刚启动时的类型表）单独的宽容度
        if (request.Options.TryGetValue(TimeoutOption, out var custom))
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(custom);
            try { return await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, cts.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"请求超时（{custom.TotalSeconds:0}s）：{request.RequestUri}");
            }
        }

        return await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
    }

    private async Task<string> RequestAsync(
        HttpMethod method, string path, object? body = null,
        TimeSpan? timeout = null, CancellationToken ct = default, bool allowEmpty = false)
    {
        var request = Build(method, path, body, timeout);
        using var response = await SendAsync(request, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var text = SptHttp.Inflate(bytes);

        if (!response.IsSuccessStatusCode)
        {
            Log.Warn($"{method} {path} -> {(int)response.StatusCode}: {Trim(text)}");
            throw new SptApiException(string.IsNullOrWhiteSpace(text)
                ? $"{(int)response.StatusCode} {response.ReasonPhrase}"
                : Trim(text));
        }

        // 实测 5.0 BE：路由存在且处理成功但**没有结果**时（例如 PUT /profile 账号不存在、
        // PUT /remove 空请求），服务端回 200 + 空 body。这里转成明确的业务异常，
        // 免得 JSON 反序列化报"服务器返回了空响应"这种看不懂的话。
        if (string.IsNullOrWhiteSpace(text))
        {
            if (allowEmpty) return "";
            throw new SptApiException(Loc.T("errEmptyResponse"));
        }

        return text;
    }

    private static string Trim(string s) => s.Length > 400 ? s[..400] + "…" : s;

    private async Task<T> GetAsync<T>(string path, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var text = await RequestAsync(HttpMethod.Get, path, null, timeout, ct);
        return Deserialize<T>(text);
    }

    private async Task<T> PutAsync<T>(string path, object? body = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var text = await RequestAsync(HttpMethod.Put, path, body, timeout, ct);
        return Deserialize<T>(text);
    }

    private static T Deserialize<T>(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, SptHttp.Json)
                   ?? throw new SptApiException("服务器返回了空响应");
        }
        catch (JsonException ex)
        {
            Log.Warn($"响应解析失败：{ex.Message} :: {Trim(text)}");
            throw new SptApiException("服务器返回了无法识别的内容（可能不是 SPT 服务端）", ex);
        }
    }

    // ------------------------------------------------------------------ 探活

    /// <summary>GET /launcher/v2/ping：服务器就绪时返回 "Pong!"。</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            var pong = await GetAsync<SptResponse<string>>("launcher/v2/ping", Fast, ct);
            return pong.Response == "Pong!";
        }
        catch (SptApiException) { return false; }
        catch (HttpRequestException) { return false; }
        catch (TimeoutException) { return false; }
    }

    /// <summary>GET /launcher/v2/version：SPT 版本（5.0 形如 "5.0.0"）。</summary>
    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        var r = await GetAsync<SptResponse<string>>("launcher/v2/version", Fast, ct);
        return r.Response ?? "";
    }

    /// <summary>GET /launcher/v2/eft-version：服务器兼容的 EFT 版本（1.3.5.1.48982）。5.0 新增。</summary>
    public async Task<string?> GetEftVersionAsync(CancellationToken ct = default)
    {
        try
        {
            var r = await GetAsync<SptResponse<string>>("launcher/v2/eft-version", Fast, ct);
            EftVersion = r.Response;
            return r.Response;
        }
        catch (SptApiException ex)
        {
            // 4.1 的服务端没有这条路由——不影响使用，只是少一条版本提示
            Log.Info($"eft-version 不可用：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// GET /launcher/v2/types：版本名 -> 描述，用于新建账号时的 edition 下拉。
    /// 5.0 里这些描述是数据库 locale 的 launcher-profile* 文案。
    /// </summary>
    public async Task<Dictionary<string, string>> GetTypesAsync(CancellationToken ct = default)
    {
        // 服务器首次启动要加载完整套数据库，第一条请求可能很慢（官方启动器给 10s，这里放宽到 60s）
        var r = await GetAsync<SptResponse<Dictionary<string, string>>>("launcher/v2/types", Slow, ct);
        return r.Response ?? [];
    }

    // ------------------------------------------------------------------ 账号

    /// <summary>GET /launcher/v2/profiles：账号列表。同时更新 HideProfiles。</summary>
    public async Task<List<MiniProfile>> GetProfilesAsync(CancellationToken ct = default)
    {
        var r = await GetAsync<SptProfilesResponse>("launcher/v2/profiles", Slow, ct);
        HideProfiles = r.HideProfiles;
        r.Response ??= [];
        Profiles = r;
        return r.Response;
    }

    /// <summary>PUT /launcher/v2/profile {username}：单个账号详情（含最新 profileId）。</summary>
    public async Task<MiniProfile> GetProfileAsync(string username, CancellationToken ct = default)
    {
        try
        {
            var r = await PutAsync<SptResponse<MiniProfile>>("launcher/v2/profile", new { username }, Fast, ct);
            return r.Response ?? throw new SptApiException(Loc.F("errProfileNotFound", username));
        }
        catch (SptApiException ex) when (ex.InnerException is null)
        {
            // 服务端对不存在的账号回 200 + 空 body（实测），换成人话
            throw new SptApiException(Loc.F("errProfileNotFound", username), ex);
        }
    }

    /// <summary>PUT /launcher/v2/login {username}：写入登录会话，成功返回 true。</summary>
    public async Task<bool> LoginAsync(string username, CancellationToken ct = default)
    {
        try
        {
            var r = await PutAsync<SptResponse<bool>>("launcher/v2/login", new { username }, Fast, ct);
            return r.Response;
        }
        catch (SptApiException ex) when (ex.InnerException is null)
        {
            return false;
        }
    }

    /// <summary>PUT /launcher/v2/register {username, edition}。5.0 响应额外带 profiles 列表。</summary>
    public async Task<SptProfilesChangedResponse> RegisterAsync(string username, string edition, CancellationToken ct = default)
    {
        return await PutAsync<SptProfilesChangedResponse>("launcher/v2/register", new { username, edition }, Slow, ct);
    }

    /// <summary>PUT /launcher/v2/remove {username}：删除账号。</summary>
    public async Task<SptProfilesChangedResponse> RemoveAsync(string username, CancellationToken ct = default)
    {
        return await PutAsync<SptProfilesChangedResponse>("launcher/v2/remove", new { username }, Slow, ct);
    }

    /// <summary>PUT /launcher/v2/wipe {username, edition}：删档（保留账号，清空进度）。</summary>
    /// <remarks>
    /// 5.0 服务端的 Wipe 返回 bool，经 NoBody 包装后**成功就是 200 + 空 body**；
    /// allowProfileWipe=false 或账号不存在时同样返回 200，但 IsWiped 不会置位。
    /// 所以这里不能用响应体判断成败，交给调用方用 GetProfileAsync 复核。
    /// </remarks>
    public async Task WipeAsync(string username, string edition, CancellationToken ct = default)
    {
        await RequestAsync(HttpMethod.Put, "launcher/v2/wipe", new { username, edition }, Slow, ct, allowEmpty: true);
    }

    public void Dispose() => _client.Dispose();
}
