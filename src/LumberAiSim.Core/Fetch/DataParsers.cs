using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Official;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Fetch;

/// <summary>
/// 価格表・RSS 以外の情報源の読み取り: 為替 (Frankfurter)、Hugging Face のモデル一覧、GitHub のリリース、
/// 総務省 技適 Web-API (JSON / XML) などの機器名、公開ページから正規表現で拾う機器名、汎用の JSON 配列。
/// </summary>
public static partial class DataParsers
{
    /// <summary>Frankfurter (ECB 参照レート) の {"base":"USD","date":"...","rates":{"JPY":156.8}}。</summary>
    public static List<StatRecord> ParseFrankfurter(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var r = doc.RootElement;
        var baseCur = r.TryGetProperty("base", out var b) ? b.GetString() ?? "" : "";
        var date = r.TryGetProperty("date", out var d) ? d.GetString() ?? "" : "";
        var list = new List<StatRecord>();
        if (!r.TryGetProperty("rates", out var rates)) return list;
        foreach (var p in rates.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Number) continue;
            list.Add(new StatRecord { Series = $"{baseCur}/{p.Name}", Period = date, Value = p.Value.GetDouble(), Unit = $"{p.Name} per {baseCur}", Note = "ECB 参照レート (Frankfurter)" });
        }
        return list;
    }

    /// <summary>Hugging Face の /api/models (配列)。</summary>
    public static List<FeedItem> ParseHfModels(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var list = new List<FeedItem>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var m in doc.RootElement.EnumerateArray())
        {
            string S(string n) => m.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            long N(string n) => m.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0;
            var id = FirstNonEmpty(S("id"), S("modelId"));
            if (id.Length == 0) continue;
            list.Add(new FeedItem
            {
                Key = id,
                Title = id,
                Link = "https://huggingface.co/" + id,
                Published = FeedParsers.ParseDate(FirstNonEmpty(S("lastModified"), S("createdAt"))),
                Summary = $"ダウンロード {N("downloads"):#,0} ・ いいね {N("likes"):#,0}" + (S("pipeline_tag").Length > 0 ? $" ・ {S("pipeline_tag")}" : "") + (S("library_name").Length > 0 ? $" ・ {S("library_name")}" : ""),
                Category = S("pipeline_tag"),
                Tag = N("downloads") >= 100_000 ? "人気" : "",
            });
        }
        return list;
    }

    /// <summary>GitHub の /repos/{owner}/{repo}/releases (配列)。</summary>
    public static List<FeedItem> ParseGithubReleases(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var list = new List<FeedItem>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            string S(string n) => r.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            var tag = S("tag_name");
            if (tag.Length == 0) continue;
            var pre = r.TryGetProperty("prerelease", out var pr) && pr.ValueKind == JsonValueKind.True;
            list.Add(new FeedItem
            {
                Key = tag,
                Title = FirstNonEmpty(S("name"), tag) + (pre ? " (プレリリース)" : ""),
                Link = S("html_url"),
                Published = FeedParsers.ParseDate(FirstNonEmpty(S("published_at"), S("created_at"))),
                Summary = FeedParsers.Shorten(S("body").Replace("\r", "").Replace("\n", " "), 500),
                Category = tag,
                Tag = pre ? "プレリリース" : "リリース",
            });
        }
        return list;
    }

    /// <summary>
    /// 汎用の JSON 配列。Params: itemsPath (ドット区切りで配列まで降りる。空なら根か最初に見つかる配列)、
    /// titleField / linkField / dateField / summaryFields (カンマ区切り) / keyField。
    /// </summary>
    public static List<FeedItem> ParseJsonList(byte[] body, SourceDef src)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var arr = FindArray(doc.RootElement, src.Param("itemsPath"));
        var list = new List<FeedItem>();
        if (arr is null) return list;
        var titleF = src.Param("titleField", "title");
        var linkF = src.Param("linkField", "url");
        var dateF = src.Param("dateField", "date");
        var keyF = src.Param("keyField", "");
        var summaryFs = src.Param("summaryFields", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var e in arr.Value.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var title = Get(e, titleF);
            if (title.Length == 0) continue;
            var link = Get(e, linkF);
            list.Add(new FeedItem
            {
                Key = FirstNonEmpty(keyF.Length > 0 ? Get(e, keyF) : "", link, title),
                Title = title,
                Link = link,
                Published = FeedParsers.ParseDate(Get(e, dateF)),
                Summary = string.Join(" ・ ", summaryFs.Select(f => Get(e, f)).Where(v => v.Length > 0)),
            });
        }
        return list;
    }

    /// <summary>
    /// 機器名の一覧 (総務省 技適 Web-API など)。JSON でも XML でも、繰り返しの要素 (オブジェクト) を 1 件として読む。
    /// 列名は Params で指定する: nameField (型式・名称)、vendorField (氏名・名称)、certField (番号)、dateField (年月日)、
    /// radioField (無線設備の種別)、itemsPath (配列・繰り返し要素の名前)。既定は技適 Web-API の列名。
    /// </summary>
    public static List<DeviceRecord> ParseDeviceList(byte[] body, SourceDef src)
    {
        var nameF = Fields(src.Param("nameField", "typeName,型式又は名称,型式,name,model,deviceName,product,productName,title"));
        var vendorF = Fields(src.Param("vendorField", "name,氏名又は名称,氏名,vendor,manufacturer,company,maker"));
        var certF = Fields(src.Param("certField", "number,番号,certNo,certificationNumber,id"));
        var dateF = Fields(src.Param("dateField", "date,年月日,certDate,approvalDate,updated"));
        var radioF = Fields(src.Param("radioField", "radioEquipmentCode,無線設備の種別,spec,radio,category"));
        var urlF = Fields(src.Param("urlField", "url,link,href"));
        var text = OfficialText.Decode(body, "");
        var rows = text.TrimStart().StartsWith('<') ? XmlRows(body, src.Param("itemsPath")) : JsonRows(body, src.Param("itemsPath"));
        var list = new List<DeviceRecord>();
        foreach (var row in rows)
        {
            var name = Pick(row, nameF);
            var vendor = Pick(row, vendorF);
            if (name.Length == 0 && vendor.Length == 0) continue;
            list.Add(new DeviceRecord
            {
                Source = src.Kind == "giteki" ? "技適 Web-API" : "機器カタログ",
                SourceName = src.Name,
                Name = name.Length > 0 ? name : vendor,
                Vendor = vendor,
                Model = name,
                Category = src.Param("category", ""),
                Connectivity = src.Param("connectivity", ""),
                Radio = Pick(row, radioF),
                CertNo = Pick(row, certF),
                CertDate = Pick(row, dateF),
                Country = src.Param("country", "日本"),
                Url = FirstNonEmpty(Pick(row, urlF), src.Param("itemUrl", "")),
                Note = src.Param("note", ""),
            });
        }
        return list;
    }

    private static string[] Fields(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Pick(Dictionary<string, string> row, string[] fields)
    {
        foreach (var f in fields)
            if (row.TryGetValue(f, out var v) && v.Length > 0) return v.Trim();
        return "";
    }

    private static IEnumerable<Dictionary<string, string>> JsonRows(byte[] body, string itemsPath)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var arr = FindArray(doc.RootElement, itemsPath) ?? FindFirstObjectArray(doc.RootElement, 0);
        if (arr is null) yield break;
        foreach (var e in arr.Value.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Flatten(e, "", row, 0);
            yield return row;
        }
    }

    /// <summary>入れ子のオブジェクト (技適の giteki[].gitekiInfo、AWS の results[]._source、WordPress の title.rendered) を
    /// 「親.子」と「子」の両方の名前で平らにする (2 段まで)。</summary>
    private static void Flatten(JsonElement e, string prefix, Dictionary<string, string> row, int depth)
    {
        foreach (var p in e.EnumerateObject())
        {
            var key = prefix.Length == 0 ? p.Name : prefix + "." + p.Name;
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.Object when depth < 2:
                    Flatten(p.Value, key, row, depth + 1);
                    break;
                case JsonValueKind.Array when depth < 2 && p.Value.GetArrayLength() > 0 && p.Value[0].ValueKind == JsonValueKind.String:
                    Set(row, key, p.Name, string.Join(" / ", p.Value.EnumerateArray().Select(x => x.GetString() ?? "")));
                    break;
                case JsonValueKind.String:
                    Set(row, key, p.Name, p.Value.GetString() ?? "");
                    break;
                case JsonValueKind.Number:
                    Set(row, key, p.Name, p.Value.GetRawText());
                    break;
                case JsonValueKind.True:
                    Set(row, key, p.Name, "true");
                    break;
                case JsonValueKind.False:
                    Set(row, key, p.Name, "false");
                    break;
            }
        }
    }

    private static void Set(Dictionary<string, string> row, string fullKey, string shortKey, string value)
    {
        row[fullKey] = value;
        row.TryAdd(shortKey, value);
    }

    /// <summary>
    /// HTML の表 (ECHONET Lite 認証製品一覧、Microsoft Edge Secured-core 機器一覧など) を機器の一覧として読む。
    /// Params: tableIndex (何番目の表か、既定 = 行数が最も多い表)、nameCol / vendorCol / modelCol / dateCol / certCol / categoryCol (0 始まりの列番号)、
    /// headerRows (読み飛ばす先頭行数、既定 1)。
    /// </summary>
    public static List<DeviceRecord> ParseHtmlTable(string html, SourceDef src)
    {
        var tables = TableRx().Matches(html).Select(m => m.Groups[1].Value).ToList();
        var list = new List<DeviceRecord>();
        if (tables.Count == 0) return list;
        List<List<string>> Rows(string t) => RowRx().Matches(t).Select(r => CellRx().Matches(r.Groups[1].Value)
            .Select(c => FeedParsers.Clean(c.Groups[1].Value)).ToList()).Where(cells => cells.Count > 0).ToList();
        var chosen = int.TryParse(src.Param("tableIndex"), out var ti) && ti >= 0 && ti < tables.Count
            ? Rows(tables[ti])
            : tables.Select(Rows).OrderByDescending(r => r.Count).First();
        int Col(string key, int fallback) => int.TryParse(src.Param(key), out var v) ? v : fallback;
        var nameCol = Col("nameCol", 0);
        var vendorCol = Col("vendorCol", 1);
        var modelCol = Col("modelCol", -1);
        var dateCol = Col("dateCol", -1);
        var certCol = Col("certCol", -1);
        var categoryCol = Col("categoryCol", -1);
        var skip = Col("headerRows", 1);
        string Cell(List<string> cells, int i) => i >= 0 && i < cells.Count ? cells[i].Trim() : "";
        foreach (var cells in chosen.Skip(skip))
        {
            var name = Cell(cells, nameCol);
            if (name.Length == 0) continue;
            list.Add(new DeviceRecord
            {
                Source = "機器カタログ",
                SourceName = src.Name,
                Name = name,
                Vendor = Cell(cells, vendorCol),
                Model = Cell(cells, modelCol),
                Category = categoryCol >= 0 ? Cell(cells, categoryCol) : src.Param("category", ""),
                Connectivity = src.Param("connectivity", ""),
                CertNo = Cell(cells, certCol),
                CertDate = Cell(cells, dateCol),
                Country = src.Param("country", ""),
                Url = src.Url,
                Note = src.Param("note", ""),
            });
        }
        return list;
    }

    [GeneratedRegex(@"<table\b[^>]*>(.*?)</table\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TableRx();

    [GeneratedRegex(@"<tr\b[^>]*>(.*?)</tr\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex RowRx();

    [GeneratedRegex(@"<t[dh]\b[^>]*>(.*?)</t[dh]\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CellRx();

    private static IEnumerable<Dictionary<string, string>> XmlRows(byte[] body, string itemsPath)
    {
        var doc = FeedParsers.LoadXml(body);
        var root = doc.Root;
        if (root is null) yield break;
        IEnumerable<XElement> items;
        if (itemsPath.Length > 0)
        {
            var name = itemsPath.Split('.')[^1];
            items = root.Descendants().Where(e => e.Name.LocalName == name);
        }
        else
        {
            // 子に要素を持つ要素のうち、同名で最も多く繰り返されるもの (同数なら項目数の多いもの) を 1 件とみなす
            var best = root.Descendants().Where(e => e.HasElements && e.Elements().All(c => !c.HasElements))
                .GroupBy(e => e.Name.LocalName).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Average(e => e.Elements().Count())).FirstOrDefault();
            items = best ?? Enumerable.Empty<XElement>();
        }
        foreach (var e in items)
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in e.Elements()) row[c.Name.LocalName] = c.Value;
            foreach (var a in e.Attributes()) row[a.Name.LocalName] = a.Value;
            yield return row;
        }
    }

    private static JsonElement? FindArray(JsonElement root, string path)
    {
        if (string.IsNullOrEmpty(path)) return root.ValueKind == JsonValueKind.Array ? root : FindFirstObjectArray(root, 0);
        var cur = root;
        foreach (var seg in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (cur.ValueKind == JsonValueKind.Object && cur.TryGetProperty(seg, out var next)) cur = next;
            else if (cur.ValueKind == JsonValueKind.Array && int.TryParse(seg, out var idx) && idx < cur.GetArrayLength()) cur = cur[idx];
            else return null;
        }
        return cur.ValueKind == JsonValueKind.Array ? cur : null;
    }

    private static JsonElement? FindFirstObjectArray(JsonElement e, int depth)
    {
        if (depth > 6) return null;
        if (e.ValueKind == JsonValueKind.Array)
            return e.GetArrayLength() > 0 && e[0].ValueKind == JsonValueKind.Object ? e : null;
        if (e.ValueKind == JsonValueKind.Object)
            foreach (var p in e.EnumerateObject())
            {
                var found = FindFirstObjectArray(p.Value, depth + 1);
                if (found is not null) return found;
            }
        return null;
    }

    private static string Get(JsonElement e, string field)
    {
        if (field.Length == 0) return "";
        var cur = e;
        foreach (var seg in field.Split('.'))
        {
            if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(seg, out var next)) return "";
            cur = next;
        }
        return cur.ValueKind switch
        {
            JsonValueKind.String => cur.GetString() ?? "",
            JsonValueKind.Number => cur.GetRawText(),
            _ => "",
        };
    }

    /// <summary>
    /// 公開ページ (メーカーの製品一覧など) から機器名を拾う。Params["itemRegex"] の名前付きグループ
    /// name / vendor / model / category を使う。正規化した本文 (1 行 = ブロック要素) の各行に当てる。
    /// </summary>
    public static List<DeviceRecord> ExtractDevicesFromPage(string normalizedText, SourceDef src)
    {
        var pattern = src.Param("itemRegex");
        var list = new List<DeviceRecord>();
        if (pattern.Length == 0) return list;
        var rx = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in normalizedText.Split('\n'))
        {
            foreach (Match m in rx.Matches(line))
            {
                var name = m.Groups["name"].Success ? m.Groups["name"].Value.Trim() : m.Value.Trim();
                if (name.Length < 2 || !seen.Add(name)) continue;
                list.Add(new DeviceRecord
                {
                    Source = "ページ抽出",
                    SourceName = src.Name,
                    Name = name,
                    Vendor = m.Groups["vendor"].Success ? m.Groups["vendor"].Value.Trim() : src.Param("vendor", src.Publisher),
                    Model = m.Groups["model"].Success ? m.Groups["model"].Value.Trim() : "",
                    Category = m.Groups["category"].Success ? m.Groups["category"].Value.Trim() : src.Param("category", ""),
                    Connectivity = src.Param("connectivity", ""),
                    Country = src.Param("country", ""),
                    Url = src.Url,
                    Note = FeedParsers.Shorten(line.Trim(), 200),
                });
            }
        }
        return list;
    }

    /// <summary>機器の一覧を前回分と比べ、新しいものに印を付ける。</summary>
    public static int MarkNewDevices(List<DeviceRecord> now, List<DeviceRecord>? before)
    {
        if (before is null) return 0;
        var prev = before.Select(d => d.DeviceKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        foreach (var d in now)
            if (!prev.Contains(d.DeviceKey))
            {
                d.IsNew = true;
                n++;
            }
        return n;
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
}
