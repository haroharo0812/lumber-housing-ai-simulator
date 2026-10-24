using System.Globalization;
using System.Text;
using System.Text.Json;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Fetch;

/// <summary>1 つの情報源を 1 つの保存先へダウンロードした結果。</summary>
public sealed record DownloadOutcome(SourceDef Source, StoreKind Store, DownloadRecord? Record, string? StoreError)
{
    public DownloadPayload Payload { get; init; } = DownloadPayload.Empty;

    public bool Ok => StoreError is null && Record is { Succeeded: true };
}

/// <summary>
/// 手動ダウンロード。利用者が選んだ情報源を取得し、利用者が選んだ保存先 (ファイル / SQL Server / 両方) へ、
/// それぞれの保存先にある前回分と比べた結果とともに記録する。自動では動かない。
/// Azure 小売価格 API は NextPageLink を追って全ページをまとめ、1 つの JSON として保存する。
/// </summary>
public sealed class DownloadService(IFetcher fetcher, Definition definition, string operatorName)
{
    public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.Now;

    /// <summary>Azure 小売価格 API の最大ページ数 (1 ページ 1,000 件)。</summary>
    public int MaxAzurePages { get; init; } = 40;

    public async Task<List<DownloadOutcome>> RunAsync(IReadOnlyList<SourceDef> sources, IReadOnlyList<IHistoryStore> stores,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var outcomes = new List<DownloadOutcome>();
        var ready = new List<IHistoryStore>();
        foreach (var s in stores)
        {
            try
            {
                await s.EnsureReadyAsync(ct).ConfigureAwait(false);
                ready.Add(s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                progress?.Report($"{StoreNames.Name(s.Kind)} を使えない: {ex.Message}");
                foreach (var src in sources) outcomes.Add(new DownloadOutcome(src, s.Kind, null, ex.Message));
            }
        }
        if (ready.Count == 0) return outcomes;

        for (var i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = sources[i];
            progress?.Report($"[{i + 1}/{sources.Count}] {src.Name} を取得中…");
            var fetched = await FetchAsync(src, progress, ct).ConfigureAwait(false);
            foreach (var store in ready)
            {
                try
                {
                    var (rec, analysis) = await RecordAsync(src, fetched, store, ct).ConfigureAwait(false);
                    outcomes.Add(new DownloadOutcome(src, store.Kind, rec, null) { Payload = analysis?.Payload ?? DownloadPayload.Empty });
                    progress?.Report($"  → {StoreNames.Name(store.Kind)}: {rec.Change} ・ {rec.Summary}{(rec.Error is null ? "" : " ・ " + rec.Error)}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    outcomes.Add(new DownloadOutcome(src, store.Kind, null, ex.Message));
                    progress?.Report($"  → {StoreNames.Name(store.Kind)}: 保存できなかった ({ex.Message})");
                }
            }
        }

        foreach (var store in ready)
        {
            var mine = outcomes.Where(o => o.Store == store.Kind).ToList();
            try
            {
                await store.LogAsync(new OperationRecord
                {
                    At = Clock(),
                    Operator = operatorName,
                    Machine = Environment.MachineName,
                    Action = "手動ダウンロード",
                    Detail = $"{mine.Count} 件 (成功 {mine.Count(o => o.Ok)}・失敗 {mine.Count(o => !o.Ok)}・変化あり {mine.Count(o => o.Record?.Change is "変化あり" or "要確認")}) 定義 v{definition.Version}",
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                progress?.Report($"{StoreNames.Name(store.Kind)} に操作履歴を書けなかった: {ex.Message}");
            }
        }
        return outcomes;
    }

    private async Task<FetchResult> FetchAsync(SourceDef src, IProgress<string>? progress, CancellationToken ct)
    {
        if (src.Kind == "azure-prices") return await FetchAzurePricesAsync(src, progress, ct).ConfigureAwait(false);
        return await fetcher.GetAsync(src.Url, ct).ConfigureAwait(false);
    }

    /// <summary>Azure 小売価格 API を NextPageLink で追い、{"url","fetchedAt","pages","items":[...]} にまとめる。</summary>
    private async Task<FetchResult> FetchAzurePricesAsync(SourceDef src, IProgress<string>? progress, CancellationToken ct)
    {
        var url = src.Url;
        var pages = 0;
        var items = new List<JsonElement>();
        var docs = new List<JsonDocument>();
        try
        {
            while (!string.IsNullOrEmpty(url) && pages < MaxAzurePages)
            {
                ct.ThrowIfCancellationRequested();
                var r = await fetcher.GetAsync(url, ct).ConfigureAwait(false);
                if (!r.Ok) return pages == 0 ? r : r with { Url = src.Url, Error = $"{pages + 1} ページ目で失敗: {r.Error}" };
                var doc = JsonDocument.Parse(Datasets.NoBom(r.Body));
                docs.Add(doc);
                pages++;
                if (doc.RootElement.TryGetProperty("Items", out var arr))
                    items.AddRange(arr.EnumerateArray());
                url = doc.RootElement.TryGetProperty("NextPageLink", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
                progress?.Report($"  Azure 価格 {pages} ページ目 ({items.Count:#,0} 件)");
            }
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteString("url", src.Url);
                w.WriteString("fetchedAt", Clock().ToString("o", CultureInfo.InvariantCulture));
                w.WriteNumber("pages", pages);
                w.WriteStartArray("items");
                foreach (var i in items) i.WriteTo(w);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return new FetchResult(src.Url, 200, "application/json", ms.ToArray(), null);
        }
        finally
        {
            foreach (var d in docs) d.Dispose();
        }
    }

    private async Task<(DownloadRecord, Analysis?)> RecordAsync(SourceDef src, FetchResult fetched, IHistoryStore store, CancellationToken ct)
    {
        var body = fetched.Body;
        var rec = new DownloadRecord
        {
            SourceId = src.Id,
            SourceName = src.Name,
            SourceKind = src.Kind,
            SourceGroup = src.Group,
            Url = fetched.Url,
            FetchedAt = Clock(),
            HttpStatus = fetched.Status,
            ContentType = fetched.ContentType,
            Bytes = body.LongLength,
            Operator = operatorName,
            Machine = Environment.MachineName,
            DefinitionVersion = definition.Version,
        };
        if (!fetched.Ok)
        {
            rec.Change = "失敗";
            rec.Error = fetched.Error ?? $"HTTP {fetched.Status}";
            rec.Summary = "取得できなかった";
            rec.Sha256 = Analyzer.Sha256([]);
            await store.SaveDownloadAsync(rec, null, DownloadPayload.Empty, ct).ConfigureAwait(false);
            return (rec, null);
        }

        var prev = await store.LatestAsync(src.Id, ct).ConfigureAwait(false);
        var prevBody = prev is null ? null : await store.LoadContentAsync(prev, ct).ConfigureAwait(false);
        Analysis a;
        try
        {
            a = Analyzer.Analyze(src, body, prevBody, definition, fetched.ContentType);
        }
        catch (Exception ex) when (ex is JsonException or System.Xml.XmlException or InvalidDataException or KeyNotFoundException or InvalidOperationException or ArgumentException)
        {
            // 形式が変わって読めないときも本文は残す (後で人が確かめられるように)
            rec.Change = "要確認";
            rec.Sha256 = Analyzer.Sha256(body);
            rec.PrevSha256 = prev?.Sha256;
            rec.Summary = $"本文を読み取れなかった ({ex.GetType().Name}: {ex.Message})";
            await store.SaveDownloadAsync(rec, body, DownloadPayload.Empty, ct).ConfigureAwait(false);
            return (rec, null);
        }

        rec.Sha256 = a.Sha256;
        rec.PrevSha256 = prev?.Sha256;
        rec.Summary = a.Summary;
        rec.ItemCount = a.ItemCount;
        rec.NewItemCount = a.NewCount;
        rec.MatchedCount = a.MatchedCount;
        rec.PriceCount = a.Prices.Count;
        rec.PriceChangedCount = a.PriceChanged;
        rec.DeviceCount = a.Devices.Count;
        rec.FactTotal = a.Checks.Count;
        rec.FactMissing = a.FactMissing;
        rec.Change = a.FactMissing > 0 ? "要確認"
            : prev is null ? "初回"
            : prev.Sha256 == a.Sha256 ? "変化なし"
            : "変化あり";
        await store.SaveDownloadAsync(rec, body, a.Payload, ct).ConfigureAwait(false);
        return (rec, a);
    }

    public static string Utf8(byte[] b) => Encoding.UTF8.GetString(b);
}
