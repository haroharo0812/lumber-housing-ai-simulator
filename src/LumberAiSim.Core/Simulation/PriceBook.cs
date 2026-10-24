using System.Globalization;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Simulation;

/// <summary>部品 1 つの単価を決めた結果 (どの単価を・どこから取ったか)。</summary>
public sealed record ResolvedPrice(double UnitPrice, string Currency, double UnitPriceJpy, string Source, string Basis, bool FromDownload);

/// <summary>
/// 単価表。定義の既定単価 (事前調査の公表価格) と、手動ダウンロードした最新の価格表 (Azure 小売価格 API / AWS Price List) を突き合わせ、
/// 最新価格があればそれを、無ければ既定単価を使う。為替は最新のダウンロード値 → 設定の既定値の順。
/// </summary>
public sealed class PriceBook
{
    private readonly List<PriceRecord> _latest;

    public double FxUsdJpy { get; }
    public string FxSource { get; }
    public double PersonMonthJpy { get; }
    public double HourlyCostJpy { get; }

    public PriceBook(IReadOnlyList<PriceRecord>? latestPrices, double fxUsdJpy, string fxSource, double personMonthJpy, double hourlyCostJpy)
    {
        _latest = latestPrices?.ToList() ?? [];
        FxUsdJpy = fxUsdJpy;
        FxSource = fxSource;
        PersonMonthJpy = personMonthJpy;
        HourlyCostJpy = hourlyCostJpy;
    }

    public int DownloadedPriceCount => _latest.Count;

    public static PriceBook Default(double fxUsdJpy = 150, double personMonthJpy = 1_200_000, double hourlyCostJpy = 4_000) =>
        new(null, fxUsdJpy, "設定の既定値", personMonthJpy, hourlyCostJpy);

    /// <summary>最新の為替レコード (USD/JPY) から PriceBook を作る。</summary>
    public static PriceBook Create(IReadOnlyList<PriceRecord>? latestPrices, IReadOnlyList<StatRecord>? stats, double defaultFx, double personMonthJpy, double hourlyCostJpy, double? overrideFx = null)
    {
        if (overrideFx is { } o && o > 0) return new PriceBook(latestPrices, o, "シナリオで指定", personMonthJpy, hourlyCostJpy);
        var fx = stats?.Where(s => s.Series == "USD/JPY" && s.Value > 0).OrderByDescending(s => s.FetchedAt).FirstOrDefault();
        return fx is null
            ? new PriceBook(latestPrices, defaultFx, "設定の既定値", personMonthJpy, hourlyCostJpy)
            : new PriceBook(latestPrices, fx.Value, $"ECB 参照レート {fx.Period} (手動ダウンロード)", personMonthJpy, hourlyCostJpy);
    }

    public double ToJpy(double value, string currency) => currency switch
    {
        "JPY" => value,
        "USD" => value * FxUsdJpy,
        "EUR" => value * FxUsdJpy * 1.08,
        _ => value * FxUsdJpy,
    };

    /// <summary>単価を決める。ダウンロード済みの価格表に鍵が当たれば最新価格、無ければ定義の既定単価。</summary>
    public ResolvedPrice Resolve(ComponentDef c)
    {
        var p = c.Pricing;
        if (p.Model == "free") return new ResolvedPrice(0, "JPY", 0, "無償", p.Basis, false);
        if (p.Model == "per-person-month" && p.Jpy is null && p.Usd is null)
            return new ResolvedPrice(PersonMonthJpy, "JPY", PersonMonthJpy, "設定の人月単価", "人月単価は設定で変えられる", false);
        if (p.Model == "quote") return new ResolvedPrice(0, "JPY", 0, "要見積 (費用に含めない)", p.Basis, false);

        var match = Match(p.PriceKey);
        if (match is not null)
        {
            var scale = p.PriceKey!.Scale > 0 ? p.PriceKey.Scale : 1;
            var unitPrice = match.Price * scale;
            var jpy = ToJpy(unitPrice, match.Currency);
            return new ResolvedPrice(unitPrice, match.Currency, jpy,
                $"価格表 {match.FetchedAt.ToLocalTime():yyyy-MM-dd} ({(match.Provider == "azure" ? "Azure 小売価格 API" : "AWS Price List")}: {match.Product} / {match.Meter} / {match.Region}{(Math.Abs(scale - 1) > 1e-9 ? $" ×{scale.ToString("0.###", CultureInfo.InvariantCulture)}" : "")})",
                p.Basis, true);
        }
        if (p.Jpy is { } j) return new ResolvedPrice(j, "JPY", j, "定義の既定単価 (JPY)", p.Basis, false);
        var usd = p.Usd ?? 0;
        return new ResolvedPrice(usd, "USD", ToJpy(usd, "USD"), $"定義の既定単価 (USD × {FxUsdJpy.ToString("0.##", CultureInfo.InvariantCulture)})", p.Basis, false);
    }

    /// <summary>鍵に当たる最新価格を 1 件選ぶ (当たりが複数なら、地域名・発効日の新しさ・メーター名で決定的に選ぶ)。</summary>
    public PriceRecord? Match(PriceKey? key)
    {
        if (key is null || _latest.Count == 0) return null;
        static bool Has(string text, string term) => term.Length == 0 || text.Contains(term, StringComparison.OrdinalIgnoreCase);
        var hits = _latest.Where(r =>
                r.Provider.Equals(key.Provider, StringComparison.OrdinalIgnoreCase)
                && Has(r.Service, key.Service)
                && Has(r.Product, key.Product)
                && key.All.All(t => Has($"{r.Product} {r.Sku} {r.Meter}", t))
                && key.None.All(t => !Has($"{r.Product} {r.Sku} {r.Meter}", t)))
            .OrderByDescending(r => r.Region.Contains("japan", StringComparison.OrdinalIgnoreCase) || r.Region.Contains("Tokyo", StringComparison.OrdinalIgnoreCase) || r.Region.Contains("ap-northeast-1", StringComparison.OrdinalIgnoreCase))
            .ThenBy(r => r.Meter.Length)
            .ThenByDescending(r => r.EffectiveDate, StringComparer.Ordinal)
            .ThenBy(r => r.Meter, StringComparer.Ordinal)
            .ToList();
        return hits.FirstOrDefault();
    }
}
