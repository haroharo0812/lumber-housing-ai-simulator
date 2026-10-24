using System.Net;
using System.Net.Http.Headers;

namespace LumberAiSim.Core.Fetch;

public sealed record FetchResult(string Url, int Status, string ContentType, byte[] Body, string? Error)
{
    public bool Ok => Error is null && Status is >= 200 and < 300;
}

/// <summary>
/// 取得の窓口。利用者が「ダウンロード」を押したときだけ使う。
/// 官公庁・ベンダーの一部サイトはブラウザ以外の User-Agent を 403 で断るため、一般的なブラウザの値を名乗る。
/// プロキシは Windows の設定 (既定のプロキシ) に従う。
/// </summary>
public interface IFetcher
{
    Task<FetchResult> GetAsync(string url, CancellationToken ct = default);
}

public sealed class HttpFetcher : IFetcher, IDisposable
{
    /// <summary>一般的なブラウザの値 (業界団体のサイトは独自の語が付いた User-Agent を 403 で断ることがある)。</summary>
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    private readonly HttpClient _http;
    private readonly long _maxBytes;

    public HttpFetcher(int maxMb = 64, TimeSpan? timeout = null)
    {
        _maxBytes = maxMb * 1024L * 1024L;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            UseProxy = true,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
            AllowAutoRedirect = true,
        };
        _http = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(180) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("ja"));
        _http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("en-US", 0.8));
        _http.DefaultRequestHeaders.Accept.ParseAdd("*/*");
    }

    public async Task<FetchResult> GetAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var type = res.Content.Headers.ContentType?.ToString() ?? "";
            if (res.Content.Headers.ContentLength is long len && len > _maxBytes)
                return new FetchResult(url, (int)res.StatusCode, type, [], $"大きすぎる ({len / 1024 / 1024} MB)。設定の上限 {_maxBytes / 1024 / 1024} MB を超える。");
            await using var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > _maxBytes)
                    return new FetchResult(url, (int)res.StatusCode, type, [], $"上限 {_maxBytes / 1024 / 1024} MB を超えたので打ち切った。");
            }
            var body = ms.ToArray();
            return res.IsSuccessStatusCode
                ? new FetchResult(url, (int)res.StatusCode, type, body, null)
                : new FetchResult(url, (int)res.StatusCode, type, body, $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UriFormatException)
        {
            return new FetchResult(url, 0, "", [], ex is TaskCanceledException ? "時間切れ" : ex.Message);
        }
    }

    public void Dispose() => _http.Dispose();
}
