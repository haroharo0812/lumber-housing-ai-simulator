using System.Globalization;
using System.Text.Json;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Fetch;

/// <summary>
/// 価格表の読み取り。Azure 小売価格 API (JSON、1 ページ 1,000 件・NextPageLink で続く) と
/// AWS Price List (リージョンごとの offer index JSON、products と terms.OnDemand)。
/// </summary>
public static class PriceParsers
{
    /// <summary>
    /// Azure 小売価格 API。アプリが複数ページをまとめた {"items":[...]} でも、API 応答そのもの {"Items":[...]} でも読める。
    /// 従量課金 (type = Consumption) だけを残す (予約・DevTest は除く)。
    /// </summary>
    public static List<PriceRecord> ParseAzure(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var root = doc.RootElement;
        var list = new List<PriceRecord>();
        if (!root.TryGetProperty("items", out var items) && !root.TryGetProperty("Items", out items)) return list;
        foreach (var i in items.EnumerateArray())
        {
            string S(string n) => i.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
            var type = S("type");
            if (type.Length > 0 && type != "Consumption") continue;
            if (!i.TryGetProperty("retailPrice", out var rp) || rp.ValueKind != JsonValueKind.Number) continue;
            list.Add(new PriceRecord
            {
                Provider = "azure",
                Service = S("serviceName"),
                Product = S("productName"),
                Sku = S("skuName"),
                Meter = S("meterName"),
                Region = S("armRegionName"),
                Unit = S("unitOfMeasure"),
                Price = rp.GetDouble(),
                Currency = S("currencyCode"),
                EffectiveDate = S("effectiveStartDate") is { Length: >= 10 } d ? d[..10] : "",
            });
        }
        return list;
    }

    /// <summary>AWS Price List の offer index。OnDemand の価格ディメンションを 1 行ずつ取り出す。</summary>
    public static List<PriceRecord> ParseAwsOffer(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var root = doc.RootElement;
        var offer = root.TryGetProperty("offerCode", out var oc) ? oc.GetString() ?? "" : "";
        var list = new List<PriceRecord>();
        if (!root.TryGetProperty("products", out var products) || !root.TryGetProperty("terms", out var terms) || !terms.TryGetProperty("OnDemand", out var onDemand))
            return list;
        foreach (var skuTerms in onDemand.EnumerateObject())
        {
            if (!products.TryGetProperty(skuTerms.Name, out var product)) continue;
            var attrs = product.TryGetProperty("attributes", out var a) ? a : default;
            string A(string n) => attrs.ValueKind == JsonValueKind.Object && attrs.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var family = product.TryGetProperty("productFamily", out var pf) ? pf.GetString() ?? "" : "";
            var productName = FirstNonEmpty(A("model"), A("featureType"), A("feature"), A("group"), A("instanceType"), A("portSpeed"), A("storageClass"), family);
            var region = FirstNonEmpty(A("location"), A("regionCode"));
            var sku = FirstNonEmpty(A("usagetype"), skuTerms.Name);
            foreach (var term in skuTerms.Value.EnumerateObject())
            {
                var eff = term.Value.TryGetProperty("effectiveDate", out var ed) ? ed.GetString() ?? "" : "";
                if (!term.Value.TryGetProperty("priceDimensions", out var dims)) continue;
                foreach (var dim in dims.EnumerateObject())
                {
                    var d = dim.Value;
                    if (!d.TryGetProperty("pricePerUnit", out var ppu) || !ppu.TryGetProperty("USD", out var usd)) continue;
                    if (!double.TryParse(usd.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var price)) continue;
                    var begin = d.TryGetProperty("beginRange", out var br) ? br.GetString() ?? "0" : "0";
                    var desc = d.TryGetProperty("description", out var de) ? de.GetString() ?? "" : "";
                    list.Add(new PriceRecord
                    {
                        Provider = "aws",
                        Service = FirstNonEmpty(A("servicecode"), offer),
                        Product = productName,
                        Sku = sku,
                        Meter = begin is "0" or "" ? desc : $"{desc} [{begin}〜]",
                        Region = region,
                        Unit = d.TryGetProperty("unit", out var u) ? u.GetString() ?? "" : "",
                        Price = price,
                        Currency = "USD",
                        EffectiveDate = eff.Length >= 10 ? eff[..10] : eff,
                    });
                }
            }
        }
        return list;
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";

    /// <summary>前回分と比べ、新しいメーターと単価が変わったメーターに印を付ける。変わったものは項目 (FeedItem) にもする。</summary>
    public static List<FeedItem> Diff(List<PriceRecord> now, List<PriceRecord>? before, string link)
    {
        var items = new List<FeedItem>();
        if (before is null) return items;
        var prev = new Dictionary<string, PriceRecord>(StringComparer.Ordinal);
        foreach (var p in before) prev[p.PriceKey] = p;
        foreach (var p in now)
        {
            if (!prev.TryGetValue(p.PriceKey, out var old))
            {
                p.IsNew = true;
                items.Add(new FeedItem
                {
                    Key = p.PriceKey,
                    Title = $"{p.Product} / {p.Meter}: 新しいメーター {Fmt(p.Price)} {p.Currency}/{p.Unit}",
                    Link = link,
                    Published = DateTimeOffset.TryParse(p.EffectiveDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null,
                    Summary = $"{p.Service} {p.Sku} ({p.Region})",
                    Category = p.Service,
                    Tag = "新メーター",
                    IsNew = true,
                });
                continue;
            }
            if (Math.Abs(old.Price - p.Price) > 1e-9)
            {
                p.IsChanged = true;
                p.PrevPrice = old.Price;
                items.Add(new FeedItem
                {
                    Key = p.PriceKey,
                    Title = $"{p.Product} / {p.Meter}: {Fmt(old.Price)} → {Fmt(p.Price)} {p.Currency}/{p.Unit}",
                    Link = link,
                    Published = DateTimeOffset.TryParse(p.EffectiveDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null,
                    Summary = $"{p.Service} {p.Sku} ({p.Region}) 変化率 {(old.Price == 0 ? "-" : ((p.Price - old.Price) / old.Price * 100).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + "%")}",
                    Category = p.Service,
                    Tag = p.Price > old.Price ? "値上げ" : "値下げ",
                    IsNew = true,
                });
            }
        }
        return items;
    }

    public static string Fmt(double v) => v switch
    {
        >= 1000 => v.ToString("#,0.##", CultureInfo.InvariantCulture),
        >= 1 => v.ToString("0.####", CultureInfo.InvariantCulture),
        _ => v.ToString("0.########", CultureInfo.InvariantCulture),
    };
}
