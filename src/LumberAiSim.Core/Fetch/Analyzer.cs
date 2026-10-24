using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Official;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Fetch;

/// <summary>取得した本文を情報源の種類ごとに読み、前回と比べた結果。</summary>
public sealed class Analysis
{
    public string Sha256 { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<FactCheckRecord> Checks { get; } = [];
    public List<FeedItem> Items { get; } = [];
    public List<PriceRecord> Prices { get; } = [];
    public List<DeviceRecord> Devices { get; } = [];
    public List<StatRecord> Stats { get; } = [];
    public int ItemCount { get; set; }
    public int NewCount { get; set; }
    public int MatchedCount { get; set; }
    public int FactMissing => Checks.Count(c => !c.Found);
    public int PriceChanged => Prices.Count(p => p.IsChanged || p.IsNew);

    public DownloadPayload Payload => new() { Checks = Checks, Items = Items, Prices = Prices, Devices = Devices, Stats = Stats };
}

/// <summary>項目を語で絞る (情報源の Keywords)。</summary>
public static class KeywordMatcher
{
    /// <summary>短い英字の語 (IoT・RAG など) は単語の区切りで照合し、誤一致を減らす。</summary>
    public static bool Hit(string text, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return false;
        if (keyword.Length <= 5 && keyword.All(c => c < 128))
            return Regex.IsMatch(text, $@"(?<![A-Za-z0-9]){Regex.Escape(keyword)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>当たった語を item に書き込み、保存対象か (語が無い情報源は全件) を返す。</summary>
    public static bool Apply(FeedItem item, SourceDef source)
    {
        var text = $"{item.Title}\n{item.Category}\n{item.Summary}";
        item.MatchedKeywords.Clear();
        foreach (var k in source.Keywords.Where(k => Hit(text, k)))
            if (!item.MatchedKeywords.Contains(k, StringComparer.OrdinalIgnoreCase)) item.MatchedKeywords.Add(k);
        return source.Keywords.Count == 0 || item.MatchedKeywords.Count > 0;
    }
}

public static class Analyzer
{
    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>出典ページの情報源 id (URL から決まる)。</summary>
    public static string PageId(string url) => "doc-" + Sha256(Encoding.UTF8.GetBytes(url))[..12];

    /// <summary>facts の URL から、出典ページ (HTML) と PDF の情報源を作る。</summary>
    public static List<SourceDef> PageSources(Definition def)
    {
        var list = new List<SourceDef>();
        foreach (var u in def.PageFactUrls)
            list.Add(new SourceDef { Id = PageId(u), Name = PageName(u), Kind = "page", Url = u, Publisher = Host(u), Trust = "定義の出典ページ", Group = "page", Description = "定義の裏付け (一節) が載っているページ" });
        foreach (var u in def.PdfFactUrls)
            list.Add(new SourceDef { Id = PageId(u), Name = PageName(u), Kind = "pdf", Url = u, Publisher = Host(u), Trust = "定義の出典 (PDF)", Group = "page", Description = "定義の裏付けの PDF (ハッシュで変化を見る)" });
        return list;
    }

    public static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    public static string PageName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var segs = u.AbsolutePath.Trim('/').Split('/');
        var tail = string.Join("/", segs.Skip(Math.Max(0, segs.Length - 3)));
        return $"{u.Host} {tail}".TrimEnd();
    }

    /// <summary>比較に使う本文 (公開ページは正規化した文字列)。</summary>
    public static string NormalizedPage(byte[] body, string contentType = "")
    {
        var raw = OfficialText.Decode(body, contentType);
        return OfficialText.Normalize(raw, OfficialText.LooksLikeHtml(raw));
    }

    /// <summary>facts のうち、この URL を出典とするもの。</summary>
    public static IEnumerable<FactDef> FactsOf(Definition def, string url) => def.Facts.Where(f => f.Url == url);

    public static Analysis Analyze(SourceDef source, byte[] body, byte[]? previous, Definition def, string contentType = "")
    {
        var a = new Analysis();
        switch (source.Kind)
        {
            case "page":
            {
                if (OfficialText.LooksLikePdf(body))
                {
                    a.Sha256 = Sha256(body);
                    a.Summary = $"PDF {body.Length:#,0} バイト (本文照合はしない)";
                    return a;
                }
                var raw = OfficialText.Decode(body, contentType);
                var text = OfficialText.Normalize(raw, OfficialText.LooksLikeHtml(raw));
                a.Sha256 = Sha256(Encoding.UTF8.GetBytes(text));
                var squashed = OfficialText.Squash(text);
                foreach (var fact in FactsOf(def, source.Url).Where(f => f.Kind is "html" or ""))
                {
                    var found = squashed.Contains(OfficialText.Squash(fact.Anchor), StringComparison.Ordinal);
                    a.Checks.Add(new FactCheckRecord { FactId = fact.Id, Url = source.Url, Found = found, Nearest = found ? [] : OfficialText.Nearest(text, fact.Anchor) });
                }
                var title = OfficialText.TitleOf(raw, text);
                a.Summary = $"一節 {a.Checks.Count - a.FactMissing}/{a.Checks.Count} 一致" + (title.Length > 0 ? $" ・ {title}" : "");
                return a;
            }
            case "pdf":
                a.Sha256 = Sha256(body);
                a.Summary = $"PDF {body.Length:#,0} バイト" + (previous is null ? "" : Sha256(previous) == a.Sha256 ? " ・ 前回と同じ" : " ・ 前回と異なる");
                return a;
            case "azure-prices":
            case "aws-prices":
            {
                a.Sha256 = Sha256(body);
                var now = source.Kind == "azure-prices" ? PriceParsers.ParseAzure(body) : PriceParsers.ParseAwsOffer(body);
                List<PriceRecord>? before = null;
                if (previous is not null)
                {
                    try
                    {
                        before = source.Kind == "azure-prices" ? PriceParsers.ParseAzure(previous) : PriceParsers.ParseAwsOffer(previous);
                    }
                    catch (System.Text.Json.JsonException)
                    {
                    }
                }
                var changed = PriceParsers.Diff(now, before, source.Url);
                a.Prices.AddRange(now);
                a.Items.AddRange(changed);
                a.ItemCount = now.Count;
                a.NewCount = changed.Count(i => i.Tag == "新メーター");
                a.MatchedCount = changed.Count(i => i.Tag is "値上げ" or "値下げ");
                var ex = now.FirstOrDefault();
                a.Summary = $"単価 {now.Count:#,0} 件" + (ex is null ? "" : $" ({ex.Currency}・{ex.Region})")
                            + (before is null ? "" : $" ・ 新メーター {a.NewCount} ・ 改定 {a.MatchedCount}");
                return a;
            }
            case "frankfurter":
            {
                a.Sha256 = Sha256(body);
                var stats = DataParsers.ParseFrankfurter(body);
                a.Stats.AddRange(stats);
                a.ItemCount = stats.Count;
                foreach (var s in stats)
                    a.Items.Add(new FeedItem { Key = $"{s.Series}|{s.Period}", Title = $"{s.Series} = {s.Value} ({s.Period})", Link = source.Url, Summary = s.Note, Category = "為替", Tag = "レート" });
                a.Summary = string.Join(" ・ ", stats.Select(s => $"{s.Series} {s.Value} ({s.Period})"));
                return a;
            }
            case "hf-models":
            {
                a.Sha256 = Sha256(body);
                var items = DataParsers.ParseHfModels(body);
                Collect(a, items, previous is null ? null : SafeKeys(previous, DataParsers.ParseHfModels), source, keepAll: true);
                a.Summary = $"モデル {a.ItemCount} 件 ・ 新着 {a.NewCount} 件";
                return a;
            }
            case "github-releases":
            {
                a.Sha256 = Sha256(body);
                var items = DataParsers.ParseGithubReleases(body);
                Collect(a, items, previous is null ? null : SafeKeys(previous, DataParsers.ParseGithubReleases), source, keepAll: true);
                a.Summary = $"リリース {a.ItemCount} 件 ・ 新着 {a.NewCount} 件" + (items.Count > 0 ? $" ・ 最新 {items[0].Title}" : "");
                return a;
            }
            case "json-list":
            {
                a.Sha256 = Sha256(body);
                var items = DataParsers.ParseJsonList(body, source);
                Collect(a, items, previous is null ? null : SafeKeys(previous, b => DataParsers.ParseJsonList(b, source)), source);
                a.Summary = $"項目 {a.ItemCount} 件 ・ 新着 {a.NewCount} 件 ・ 語に当たる {a.MatchedCount} 件";
                return a;
            }
            case "giteki":
            case "device-list":
            {
                a.Sha256 = Sha256(body);
                var devices = DataParsers.ParseDeviceList(body, source);
                List<DeviceRecord>? before = null;
                if (previous is not null)
                {
                    try
                    {
                        before = DataParsers.ParseDeviceList(previous, source);
                    }
                    catch (Exception ex) when (ex is System.Text.Json.JsonException or System.Xml.XmlException or InvalidDataException)
                    {
                    }
                }
                a.NewCount = DataParsers.MarkNewDevices(devices, before);
                a.Devices.AddRange(devices);
                a.ItemCount = devices.Count;
                var vendors = devices.Select(d => d.Vendor).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                a.Summary = $"機器 {devices.Count:#,0} 件 ・ 事業者 {vendors} 社" + (before is null ? "" : $" ・ 新規 {a.NewCount} 件");
                return a;
            }
            case "page-list":
            case "html-table":
            {
                var raw = OfficialText.Decode(body, contentType);
                var text = OfficialText.Normalize(raw, OfficialText.LooksLikeHtml(raw));
                a.Sha256 = Sha256(Encoding.UTF8.GetBytes(text));
                var devices = source.Kind == "html-table" ? DataParsers.ParseHtmlTable(raw, source) : DataParsers.ExtractDevicesFromPage(text, source);
                List<DeviceRecord>? before = null;
                if (previous is not null)
                {
                    var prevRaw = OfficialText.Decode(previous, "");
                    before = source.Kind == "html-table"
                        ? DataParsers.ParseHtmlTable(prevRaw, source)
                        : DataParsers.ExtractDevicesFromPage(OfficialText.Normalize(prevRaw, OfficialText.LooksLikeHtml(prevRaw)), source);
                }
                a.NewCount = DataParsers.MarkNewDevices(devices, before);
                a.Devices.AddRange(devices);
                a.ItemCount = devices.Count;
                a.Summary = $"機器名 {devices.Count} 件を抽出" + (before is null ? "" : $" ・ 新規 {a.NewCount} 件");
                return a;
            }
            default:
            {
                a.Sha256 = Sha256(body);
                var items = FeedParsers.ParseFeed(body);
                Collect(a, items, previous is null ? null : SafeKeys(previous, FeedParsers.ParseFeed), source);
                a.Summary = $"項目 {a.ItemCount} 件 ・ 新着 {a.NewCount} 件 ・ 語に当たる {a.MatchedCount} 件 ・ 保存 {a.Items.Count} 件";
                return a;
            }
        }
    }

    private static HashSet<string>? SafeKeys(byte[] previous, Func<byte[], List<FeedItem>> parse)
    {
        try
        {
            return parse(previous).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or System.Text.Json.JsonException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>新着・語の一致を判定し、保存する項目 (新着か、語に当たる) を残す。新着は語に当たらなくても残す (見落とさないため)。</summary>
    private static void Collect(Analysis a, List<FeedItem> items, HashSet<string>? prevKeys, SourceDef source, bool keepAll = false)
    {
        a.ItemCount = items.Count;
        foreach (var i in items)
        {
            i.IsNew = prevKeys is not null && !prevKeys.Contains(i.Key);
            var relevant = KeywordMatcher.Apply(i, source);
            if (i.IsNew) a.NewCount++;
            if (i.MatchedKeywords.Count > 0) a.MatchedCount++;
            if (keepAll || relevant || i.IsNew) a.Items.Add(i);
        }
    }

    /// <summary>保存済みの本文 2 つを、比べやすい文字列にする (公開ページは正規化した本文、JSON は整形)。</summary>
    public static string ComparableText(string kind, byte[] body)
    {
        if (kind is "page" or "page-list" or "html-table") return OfficialText.LooksLikePdf(body) ? $"(PDF {body.Length:#,0} バイト)" : NormalizedPage(body);
        if (kind == "pdf") return $"(PDF {body.Length:#,0} バイト・SHA-256 {Sha256(body)})";
        var text = OfficialText.Decode(body, "");
        if (kind is "azure-prices" or "aws-prices" or "frankfurter" or "hf-models" or "github-releases" or "json-list" or "giteki" or "device-list")
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(Datasets.NoBom(body));
                return System.Text.Json.JsonSerializer.Serialize(doc.RootElement, new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            catch (System.Text.Json.JsonException)
            {
                return text;
            }
        }
        return text.Replace("><", ">\n<", StringComparison.Ordinal);
    }
}
