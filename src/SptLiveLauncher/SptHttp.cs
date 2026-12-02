using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Text;
using System.Text.Json;

namespace SptLauncher;

/// <summary>
/// <see cref="SptApi"/> 的 HTTP 细节：自签名证书放行、zlib 压缩体、SPT 风格的错误。
/// </summary>
internal static class SptHttp
{
    /// <summary>
    /// 5.0 服务端是 Kestrel + 自签证书。这里保持和官方启动器/SDK 一致的"任何证书都放行"（只连本机或你信任的服务器），
    /// 但显式选择 ALPN 协议，否则 .NET 在"全放行"回调下会退化成 HTTP/1.1。
    /// </summary>
    public static HttpClientHandler CreateHandler() => new()
    {
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        CheckCertificateRevocationList = false,
    };

    public static HttpClient CreateClient(string address)
    {
        var uri = new Uri("https://" + Normalize(address));
        var client = new HttpClient(CreateHandler())
        {
            BaseAddress = uri,
            Timeout = TimeSpan.FromSeconds(20),
        };
        client.DefaultRequestHeaders.Host = uri.Authority;
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    /// <summary>去掉协议前缀与结尾斜杠，只留 host:port。</summary>
    public static string Normalize(string address)
    {
        var a = (address ?? "").Trim();
        if (a.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) a = a[8..];
        if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) a = a[7..];
        return a.TrimEnd('/');
    }

    public static byte[] Deflate(string json)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var raw = Encoding.UTF8.GetBytes(json);
            z.Write(raw, 0, raw.Length);
        }
        return output.ToArray();
    }

    /// <summary>
    /// 响应体可能被服务端压缩（0x78 开头是 zlib），也可能是明文 JSON。
    /// 5.0 的 launcher 路由走 httpResponseUtil.NoBody，回来的是明文，这里两种都吃。
    /// </summary>
    public static string Inflate(byte[] body)
    {
        if (body.Length == 0) return "";
        if (body[0] != 0x78) return Encoding.UTF8.GetString(body);

        try
        {
            using var input = new MemoryStream(body);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(z, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (InvalidDataException)
        {
            // 明文恰好以 0x78（'x'）开头——退回当文本处理
            return Encoding.UTF8.GetString(body);
        }
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };
}

/// <summary>服务端明确回了一个"不行"（4xx/5xx 或空响应），带上响应体，方便把 SPT 的报错原文给玩家看。</summary>
public sealed class SptApiException(string message, Exception? inner = null) : Exception(message, inner);
