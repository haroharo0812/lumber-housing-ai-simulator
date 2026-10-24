namespace LumberAiSim.Core.Model;

public sealed record ValidationResult(List<string> Errors, List<string> Warnings)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>定義の検査。誤り (参照切れ・重複・必須欠け) があれば取り込まない。注意は取り込めるが画面で知らせる。</summary>
public static class DefinitionValidator
{
    public static readonly string[] SegmentIds = ["forest", "mill", "distribution", "sales", "site", "after", "corporate"];

    public static readonly string[] SourceKinds =
        ["rss", "page", "pdf", "azure-prices", "aws-prices", "frankfurter", "hf-models", "github-releases", "json-list", "giteki", "device-list", "page-list", "html-table"];

    public static readonly string[] PricingModels =
        ["per-million-tokens", "per-hour", "per-unit-month", "per-user-month", "per-million-messages", "per-1000-pages", "per-1000-images", "per-gb-month",
         "per-device-month", "fixed-month", "per-person-month", "one-time", "per-unit", "free", "quote"];

    public static readonly string[] QtyRules =
        ["fixed", "users", "queries", "tokens-in", "tokens-out", "tokens-in-docs", "tokens-out-docs", "pages", "images", "hours", "hours-ha", "iot-devices", "iot-msgs",
         "iot-conn-minutes", "iot-hub-units", "iot-gateways", "sims", "storage-gb", "gpu-hours", "sites", "warehouses", "factories", "showrooms", "offices", "houses", "ops-fte", "one"];

    public static readonly string[] Layers =
        ["利用者", "端末・現場", "IoT・接続", "ネットワーク(IaaS連携)", "取込・連携", "データ基盤", "AI", "アプリ・体験", "統制・セキュリティ", "運用"];

    public static ValidationResult Validate(Definition d)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        void Dup<T>(IEnumerable<T> items, Func<T, string> id, string what)
        {
            foreach (var g in items.GroupBy(id, StringComparer.Ordinal).Where(g => g.Count() > 1)) errors.Add($"{what} の id が重複: {g.Key}");
            foreach (var x in items.Where(x => string.IsNullOrWhiteSpace(id(x)))) errors.Add($"{what} に id の無いものがある");
        }
        Dup(d.Segments, s => s.Id, "segments");
        Dup(d.UseCases, u => u.Id, "useCases");
        Dup(d.Cases, c => c.Id, "cases");
        Dup(d.Technologies, t => t.Id, "technologies");
        Dup(d.IotDevices, i => i.Id, "iotDevices");
        Dup(d.Regulations, r => r.Id, "regulations");
        Dup(d.Stats, s => s.Id, "stats");
        Dup(d.Lessons, l => l.Id, "lessons");
        Dup(d.Components, c => c.Id, "components");
        Dup(d.Patterns, p => p.Id, "patterns");
        Dup(d.Sources, s => s.Id, "sources");
        Dup(d.Facts, f => f.Id, "facts");

        var facts = d.Facts.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var segments = d.Segments.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var useCases = d.UseCases.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        var components = d.Components.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var patterns = d.Patterns.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var s in SegmentIds)
            if (!segments.Contains(s)) errors.Add($"segments に {s} が無い");

        void Fact(string? id, string where)
        {
            if (id is not null && id.Length > 0 && !facts.Contains(id)) errors.Add($"{where} の factRef {id} が facts に無い");
        }
        void Seg(string id, string where)
        {
            if (!segments.Contains(id)) errors.Add($"{where} の segment {id} が無い");
        }

        foreach (var f in d.Facts)
        {
            if (!f.Url.StartsWith("https://", StringComparison.Ordinal)) errors.Add($"fact {f.Id} の URL が https でない: {f.Url}");
            if (f.Kind is not ("html" or "pdf" or "json" or "")) errors.Add($"fact {f.Id} の kind が不正: {f.Kind}");
            if (f.Kind is "html" or "" && f.Anchor.Trim().Length < 6) warnings.Add($"fact {f.Id} の一節が短い");
        }
        foreach (var u in d.UseCases)
        {
            Seg(u.Segment, $"useCase {u.Id}");
            foreach (var k in u.Kpis) Fact(k.FactRef, $"useCase {u.Id} kpi");
            foreach (var s in u.Sizing) Fact(s.FactRef, $"useCase {u.Id} sizing");
            foreach (var r in u.FactRefs) Fact(r, $"useCase {u.Id}");
            foreach (var p in u.PatternRefs) if (!patterns.Contains(p)) errors.Add($"useCase {u.Id} の patternRef {p} が無い");
            if (u.Iot && u.IotDeviceCategories.Count == 0) warnings.Add($"useCase {u.Id} は IoT だが機器カテゴリが無い");
        }
        foreach (var c in d.Cases)
        {
            Seg(c.Segment, $"case {c.Id}");
            Fact(c.FactRef, $"case {c.Id}");
            if (c.FactRef is null) warnings.Add($"case {c.Id} に出典が無い");
            if (c.Confidence is not ("確定" or "推論")) errors.Add($"case {c.Id} の confidence が不正: {c.Confidence}");
        }
        foreach (var t in d.Technologies)
        {
            foreach (var r in t.FactRefs) Fact(r, $"technology {t.Id}");
            foreach (var p in t.Prices)
            {
                Fact(p.FactRef, $"technology {t.Id} price");
                if (p.Currency is not ("USD" or "JPY" or "EUR")) warnings.Add($"technology {t.Id} の価格通貨が {p.Currency}");
            }
        }
        foreach (var i in d.IotDevices)
        {
            Seg(i.Segment, $"iotDevice {i.Id}");
            Fact(i.FactRef, $"iotDevice {i.Id}");
            if (i.Name.Trim().Length == 0) errors.Add($"iotDevice {i.Id} の製品名が無い");
        }
        foreach (var r in d.Regulations)
        {
            foreach (var x in r.FactRefs) Fact(x, $"regulation {r.Id}");
            foreach (var k in r.KeyDates)
                if (!DateOnly.TryParse(k.Date, out _) && !System.Text.RegularExpressions.Regex.IsMatch(k.Date, @"^\d{4}(-\d{2})?$"))
                    errors.Add($"regulation {r.Id} の日付が不正: {k.Date}");
        }
        foreach (var s in d.Stats) Fact(s.FactRef, $"stat {s.Id}");
        foreach (var l in d.Lessons) Fact(l.FactRef, $"lesson {l.Id}");

        foreach (var c in d.Components)
        {
            if (!PricingModels.Contains(c.Pricing.Model)) errors.Add($"component {c.Id} の pricing.model が不正: {c.Pricing.Model}");
            if (!Layers.Contains(c.Layer)) errors.Add($"component {c.Id} の layer が不正: {c.Layer}");
            if (c.Pricing.Model is not ("free" or "quote" or "per-person-month") && c.Pricing.Usd is null && c.Pricing.Jpy is null) errors.Add($"component {c.Id} に単価が無い");
            Fact(c.Pricing.FactRef, $"component {c.Id}");
            foreach (var (cloud, alt) in c.Alternatives)
                if (!components.Contains(alt)) errors.Add($"component {c.Id} の alternatives[{cloud}] = {alt} が無い");
            if (c.Pricing.PriceKey is { } k && k.Provider is not ("azure" or "aws")) errors.Add($"component {c.Id} の priceKey.provider が不正: {k.Provider}");
        }
        foreach (var p in d.Patterns)
        {
            if (p.Variants.Count == 0) errors.Add($"pattern {p.Id} に variants が無い");
            foreach (var u in p.UseCaseRefs) if (!useCases.Contains(u)) errors.Add($"pattern {p.Id} の useCaseRef {u} が無い");
            foreach (var v in p.Variants)
            {
                if (v.Components.Count == 0) errors.Add($"pattern {p.Id}/{v.Cloud} に components が無い");
                foreach (var c in v.Components)
                {
                    if (!components.Contains(c.Ref)) errors.Add($"pattern {p.Id}/{v.Cloud} の部品 {c.Ref} が無い");
                    var rule = c.QtyRule.Split(':')[0];
                    if (!QtyRules.Contains(rule)) errors.Add($"pattern {p.Id}/{v.Cloud} の数量規則が不正: {c.QtyRule}");
                }
                if (v.Hops.Count < 3) warnings.Add($"pattern {p.Id}/{v.Cloud} の経路 (hops) が 3 未満");
                foreach (var h in v.Hops)
                {
                    if (!Layers.Contains(h.Layer)) errors.Add($"pattern {p.Id}/{v.Cloud} hop {h.Id} の layer が不正: {h.Layer}");
                    foreach (var r in h.ComponentRefs) if (!components.Contains(r)) errors.Add($"pattern {p.Id}/{v.Cloud} hop {h.Id} の部品 {r} が無い");
                }
                foreach (var b in v.BuildSteps) Fact(b.FactRef, $"pattern {p.Id}/{v.Cloud} step {b.No}");
            }
            foreach (var c in p.Controls)
            {
                Fact(c.FactRef, $"pattern {p.Id} control {c.Id}");
                if (c.Level is not ("必須" or "推奨" or "任意")) errors.Add($"pattern {p.Id} control {c.Id} の level が不正: {c.Level}");
            }
            foreach (var r in p.FactRefs) Fact(r, $"pattern {p.Id}");
            if (p.Phases.Count == 0) warnings.Add($"pattern {p.Id} に導入工程 (phases) が無い");
        }
        foreach (var s in d.Sources)
        {
            if (!SourceKinds.Contains(s.Kind)) errors.Add($"source {s.Id} の kind が不正: {s.Kind}");
            if (!s.Url.StartsWith("https://", StringComparison.Ordinal) && !s.Url.StartsWith("http://", StringComparison.Ordinal)) errors.Add($"source {s.Id} の URL が不正: {s.Url}");
            if (s.Kind == "page-list" && s.Param("itemRegex").Length == 0) errors.Add($"source {s.Id} (page-list) に itemRegex が無い");
        }
        return new ValidationResult(errors, warnings);
    }
}
