using System.Text.Json;
using System.Text.Json.Serialization;

namespace LumberAiSim.Core.Model;

/// <summary>
/// 定義 = アプリが持つ知識のすべて。木材建材・住宅販売の 7 セグメントにわたる AI ユースケース、国内外の事例、
/// 技術・製品と公表価格、IoT 機器 (具体的な製品名)、規制・制度、業界統計、構築例の部品と参照パターン、
/// 手動で取りに行く情報源、そしてそれらを裏付ける出典 (facts)。
/// 定義は利用者が手動で取り込んだときだけ変わる (自動更新はしない)。
/// </summary>
public sealed class Definition
{
    public int Version { get; set; } = 1;
    public string Title { get; set; } = "木材建材・住宅 AI 構築シミュレーター 定義";

    /// <summary>事前調査で出典を確かめた日 (yyyy-MM-dd)。</summary>
    public string CapturedAt { get; set; } = "";

    public string Note { get; set; } = "";

    public List<SegmentDef> Segments { get; set; } = [];
    public List<UseCaseDef> UseCases { get; set; } = [];
    public List<CaseDef> Cases { get; set; } = [];
    public List<TechnologyDef> Technologies { get; set; } = [];
    public List<IotDeviceDef> IotDevices { get; set; } = [];
    public List<RegulationDef> Regulations { get; set; } = [];
    public List<StatDef> Stats { get; set; } = [];
    public List<LessonDef> Lessons { get; set; } = [];
    public List<ComponentDef> Components { get; set; } = [];
    public List<PatternDef> Patterns { get; set; } = [];
    public List<SourceDef> Sources { get; set; } = [];
    public List<FactDef> Facts { get; set; } = [];

    /// <summary>事前調査で確かめきれなかったこと (推測で埋めずに残したもの)。</summary>
    public List<string> ResearchNotes { get; set; } = [];

    private Dictionary<string, FactDef>? _factIndex;

    public FactDef? Fact(string? id)
    {
        if (id is null) return null;
        _factIndex ??= Facts.GroupBy(f => f.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return _factIndex.GetValueOrDefault(id);
    }

    public SegmentDef? Segment(string? id) => id is null ? null : Segments.FirstOrDefault(s => s.Id == id);
    public UseCaseDef? UseCase(string? id) => id is null ? null : UseCases.FirstOrDefault(u => u.Id == id);
    public ComponentDef? Component(string? id) => id is null ? null : Components.FirstOrDefault(c => c.Id == id);
    public PatternDef? Pattern(string? id) => id is null ? null : Patterns.FirstOrDefault(p => p.Id == id);
    public TechnologyDef? Technology(string? id) => id is null ? null : Technologies.FirstOrDefault(t => t.Id == id);
    public SourceDef? Source(string id) => Sources.FirstOrDefault(s => s.Id == id);

    public string SegmentName(string? id) => Segment(id)?.Name ?? id ?? "";

    /// <summary>出典のうち HTML / テキストのページ (一節の照合ができるもの) の URL を重複なく。</summary>
    [JsonIgnore]
    public IEnumerable<string> PageFactUrls => Facts.Where(f => f.Kind is "html" or "" && f.Url.StartsWith("https://", StringComparison.Ordinal))
        .Select(f => f.Url).Distinct(StringComparer.Ordinal);

    /// <summary>PDF の出典 (本文照合はせず、取り直してハッシュを比べる)。</summary>
    [JsonIgnore]
    public IEnumerable<string> PdfFactUrls => Facts.Where(f => f.Kind == "pdf" && f.Url.StartsWith("https://", StringComparison.Ordinal))
        .Select(f => f.Url).Distinct(StringComparer.Ordinal);

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static Definition Parse(string json) =>
        JsonSerializer.Deserialize<Definition>(json, Json) ?? throw new InvalidDataException("定義が空です。");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public Definition Clone() => Parse(ToJson());

    private static string? _bundledJson;

    /// <summary>実行ファイルに埋め込んだ定義 (2026-10-24 の事前調査)。</summary>
    public static Definition Bundled() => Parse(_bundledJson ??= ReadResource("definitions.json")
        ?? throw new InvalidDataException("埋め込みの定義が見つかりません。"));

    public static string? ReadResource(string name)
    {
        using var s = typeof(Definition).Assembly.GetManifestResourceStream(name);
        if (s is null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

/// <summary>バリューチェーンのセグメント (森林・原木 → … → アフター・居住、本社・共通)。</summary>
public sealed class SegmentDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Order { get; set; }
    public string Description { get; set; } = "";
}

/// <summary>AI ユースケース 1 つ (例: 見積・積算の自動化)。</summary>
public sealed class UseCaseDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>区分 (ナレッジ検索(RAG) / 営業・接客AI / 設計自動化 / 見積・積算AI / … )。</summary>
    public string UseCase { get; set; } = "";

    public string Segment { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Problem { get; set; } = "";
    public List<string> AiTech { get; set; } = [];
    public List<string> DataNeeds { get; set; } = [];
    public bool Iot { get; set; }
    public List<string> IotDeviceCategories { get; set; } = [];
    public List<KpiDef> Kpis { get; set; } = [];

    /// <summary>成熟 | 商用事例あり | 実証段階 | 研究段階</summary>
    public string Maturity { get; set; } = "";

    public List<string> Pitfalls { get; set; } = [];
    public List<SizingDef> Sizing { get; set; } = [];
    public List<string> PatternRefs { get; set; } = [];
    public List<string> FactRefs { get; set; } = [];

    public override string ToString() => Name;
}

public sealed class KpiDef
{
    public string Name { get; set; } = "";
    public string TypicalEffect { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>費用計算の前提値 (例: 1 問合せの入力トークン数)。</summary>
public sealed class SizingDef
{
    public string Key { get; set; } = "";
    public double Value { get; set; }
    public string Note { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>国内外の事例 1 件。</summary>
public sealed class CaseDef
{
    public string Id { get; set; } = "";
    public string Company { get; set; } = "";
    public string Country { get; set; } = "";
    public string Segment { get; set; } = "";
    public string UseCase { get; set; } = "";
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Year { get; set; } = "";
    public string Outcome { get; set; } = "";
    public string Tech { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Scale { get; set; } = "";
    public bool Iot { get; set; }
    public string Cloud { get; set; } = "";
    public string SourceType { get; set; } = "";

    /// <summary>確定 (出典本文で確認) | 推論</summary>
    public string Confidence { get; set; } = "";

    public string? FactRef { get; set; }
    public string Lesson { get; set; } = "";

    [JsonIgnore]
    public bool IsDomestic => Country is "日本";
}

/// <summary>技術・製品 (クラウド AI 基盤、LLM、文書 AI、建設 DX SaaS、IoT 基盤、GPU など)。</summary>
public sealed class TechnologyDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Category { get; set; } = "";
    public string Cloud { get; set; } = "";
    public string TokyoRegion { get; set; } = "";
    public string DataResidency { get; set; } = "";
    public string Japanese { get; set; } = "";
    public string Status { get; set; } = "";
    public string PricingModel { get; set; } = "";
    public List<PriceDef> Prices { get; set; } = [];
    public string Url { get; set; } = "";
    public List<string> UseCases { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<string> FactRefs { get; set; } = [];

    public override string ToString() => Name;
}

/// <summary>公表価格 1 件 (数値 + 単位 + 通貨 + リージョン)。</summary>
public sealed class PriceDef
{
    public string Item { get; set; } = "";
    public double Value { get; set; }
    public string Currency { get; set; } = "USD";
    public string Unit { get; set; } = "";
    public string Region { get; set; } = "";
    public string AsOf { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>IoT 機器 (具体的な製品名・型番)。</summary>
public sealed class IotDeviceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Country { get; set; } = "";
    public string Category { get; set; } = "";
    public string Segment { get; set; } = "";
    public List<string> UseCases { get; set; } = [];
    public string Measures { get; set; } = "";
    public List<string> Connectivity { get; set; } = [];
    public string Power { get; set; } = "";
    public string CloudIntegration { get; set; } = "";
    public string Api { get; set; } = "";
    public string Price { get; set; } = "";
    public string AvailabilityJapan { get; set; } = "";
    public string Giteki { get; set; } = "";
    public string Url { get; set; } = "";
    public string? FactRef { get; set; }
    public string Notes { get; set; } = "";

    public override string ToString() => $"{Vendor} {Name}";
}

/// <summary>法令・制度・ガイドライン・標準。</summary>
public sealed class RegulationDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Jurisdiction { get; set; } = "";
    public string Area { get; set; } = "";
    public string Status { get; set; } = "";
    public List<KeyDate> KeyDates { get; set; } = [];
    public string Summary { get; set; } = "";
    public string Implication { get; set; } = "";
    public List<string> AppliesTo { get; set; } = [];
    public string Url { get; set; } = "";
    public List<string> FactRefs { get; set; } = [];

    /// <summary>今日以降で最も近い期日 (無ければ null)。</summary>
    public KeyDate? NextDate(DateOnly today) =>
        KeyDates.Where(k => DateOnly.TryParse(k.Date, out var d) && d >= today).OrderBy(k => k.Date, StringComparer.Ordinal).FirstOrDefault();
}

public sealed class KeyDate
{
    public string Date { get; set; } = "";
    public string Event { get; set; } = "";
}

/// <summary>業界統計・市場の数値 1 件。</summary>
public sealed class StatDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double? Value { get; set; }
    public string Unit { get; set; } = "";
    public string Period { get; set; } = "";
    public string Source { get; set; } = "";
    public string Trend { get; set; } = "";
    public string Implication { get; set; } = "";
    public string? FactRef { get; set; }
    public string? ApiUrl { get; set; }
}

/// <summary>失敗・撤退からの教訓。</summary>
public sealed class LessonDef
{
    public string Id { get; set; } = "";
    public string Company { get; set; } = "";
    public string Year { get; set; } = "";
    public string What { get; set; } = "";
    public string Why { get; set; } = "";
    public string Lesson { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>構築例の部品 1 つ (クラウドのサービス、IoT 機器、回線、人員など)。</summary>
public sealed class ComponentDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Azure | AWS | GCP | SaaS | オンプレ | IoT | 共通</summary>
    public string Cloud { get; set; } = "";

    /// <summary>llm | embedding | search | doc-ai | vision | ml | gpu | data-lake | db | etl | stream | integration | api | app | identity | security | monitor | network | iot-hub | iot-edge | iot-device | connectivity | device-mgmt | digital-twin | storage | people | saas | copilot | onprem</summary>
    public string Kind { get; set; } = "";

    /// <summary>利用者 | 端末・現場 | IoT・接続 | ネットワーク(IaaS連携) | 取込・連携 | データ基盤 | AI | アプリ・体験 | 統制・セキュリティ | 運用</summary>
    public string Layer { get; set; } = "";

    public string Role { get; set; } = "";
    public PricingDef Pricing { get; set; } = new();

    /// <summary>他クラウドでの同等部品 (クラウド名 → 部品 id)。</summary>
    public Dictionary<string, string> Alternatives { get; set; } = [];

    public string SecurityNotes { get; set; } = "";
    public string Notes { get; set; } = "";
    public string? TechRef { get; set; }
    public string? DeviceRef { get; set; }

    public override string ToString() => Name;
}

/// <summary>部品の単価。定義の既定値と、手動ダウンロードした最新価格 (PriceKey で照合) のどちらかを使う。</summary>
public sealed class PricingDef
{
    /// <summary>per-million-tokens | per-hour | per-unit-month | per-user-month | per-million-messages | per-1000-pages | per-1000-images | per-gb-month | per-device-month | fixed-month | per-person-month | one-time | per-unit | free | quote</summary>
    public string Model { get; set; } = "fixed-month";

    public string Unit { get; set; } = "";
    public double? Usd { get; set; }
    public double? Jpy { get; set; }
    public string Basis { get; set; } = "";
    public string? FactRef { get; set; }
    public PriceKey? PriceKey { get; set; }

    [JsonIgnore]
    public bool IsOneTime => Model == "one-time";

    [JsonIgnore]
    public bool IsQuote => Model is "quote";
}

/// <summary>手動ダウンロードした価格表 (Azure 小売価格 API / AWS Price List) の中から単価を探す鍵。</summary>
public sealed class PriceKey
{
    /// <summary>azure | aws</summary>
    public string Provider { get; set; } = "";

    /// <summary>Azure: serviceName、AWS: サービス コード (AmazonBedrock など)。</summary>
    public string Service { get; set; } = "";

    /// <summary>Azure: productName に含まれる語。AWS: 製品属性 (model など) に含まれる語。</summary>
    public string Product { get; set; } = "";

    /// <summary>メーター名 (Azure) / 価格の説明と usagetype (AWS) にすべて含まれていなければならない語 (大文字小文字は区別しない)。</summary>
    public List<string> All { get; set; } = [];

    /// <summary>含まれていてはいけない語。</summary>
    public List<string> None { get; set; } = [];

    /// <summary>価格表の単位を部品の単位に合わせる倍率 (例: 価格表が 1K トークン単価で部品が 100 万トークンなら 1000)。</summary>
    public double Scale { get; set; } = 1;
}

/// <summary>参照パターン (構築例の型)。ユースケースに対応し、クラウドごとの変種を持つ。</summary>
public sealed class PatternDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> UseCaseRefs { get; set; } = [];
    public string Summary { get; set; } = "";
    public bool Iot { get; set; }
    public List<string> IotDeviceCategories { get; set; } = [];
    public string IaasIntegration { get; set; } = "";
    public List<PatternVariant> Variants { get; set; } = [];
    public List<SizingDef> Assumptions { get; set; } = [];
    public List<ControlDef> Controls { get; set; } = [];
    public List<RiskDef> Risks { get; set; } = [];
    public List<PhaseDef> Phases { get; set; } = [];
    public List<string> Kpis { get; set; } = [];

    /// <summary>効果試算の既定値: 利用者 1 人 1 月あたりの削減時間。</summary>
    public double HoursSavedPerUserPerMonth { get; set; }

    public List<string> FactRefs { get; set; } = [];

    public PatternVariant? Variant(string cloud) =>
        Variants.FirstOrDefault(v => v.Cloud == cloud) ?? Variants.FirstOrDefault(v => v.Cloud is "共通" or "マルチ");

    public double Assumption(string key, double fallback) =>
        Assumptions.FirstOrDefault(a => a.Key == key)?.Value ?? fallback;

    public override string ToString() => Name;
}

/// <summary>クラウドごとの変種 (部品の組み合わせと経路)。</summary>
public sealed class PatternVariant
{
    /// <summary>Azure | AWS | GCP | オンプレ | SaaS | 共通</summary>
    public string Cloud { get; set; } = "";

    public string Name { get; set; } = "";
    public List<ComponentRef> Components { get; set; } = [];
    public List<Hop> Hops { get; set; } = [];
    public List<BuildStep> BuildSteps { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<string> FactRefs { get; set; } = [];
}

/// <summary>パターンが使う部品と、数量の決め方。</summary>
public sealed class ComponentRef
{
    public string Ref { get; set; } = "";

    /// <summary>
    /// 数量規則: fixed | users | queries | tokens-in | tokens-out | tokens-in-docs | tokens-out-docs | pages | images | hours | hours-ha |
    /// iot-devices[:カテゴリ] | iot-msgs | iot-conn-minutes | iot-hub-units | iot-gateways | sims | storage-gb | gpu-hours | sites | warehouses | factories |
    /// showrooms | offices | houses | ops-fte | one
    /// </summary>
    public string QtyRule { get; set; } = "fixed";

    /// <summary>規則の係数 (fixed のときは数量そのもの)。</summary>
    public double Factor { get; set; } = 1;

    /// <summary>この部品を入れる条件 (空 = 常に)。hybrid | hybrid-vpn | hybrid-50m | hybrid-100m | hybrid-1g | redundant | residency-japan | m365 | no-m365 | iot | llm-standard | llm-high | llm-low | llm-domestic | llm-local | gpu-local | crm:<種類></summary>
    public string Condition { get; set; } = "";

    public string Note { get; set; } = "";
}

/// <summary>構成図の箱 1 つ。</summary>
public sealed class Hop
{
    public string Id { get; set; } = "";

    /// <summary>user | device | site-iot | gateway | connectivity | network | onprem | ingest | data | ai | app | identity | security | monitor | saas</summary>
    public string Kind { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>利用者 | 端末・現場 | IoT・接続 | ネットワーク(IaaS連携) | 取込・連携 | データ基盤 | AI | アプリ・体験 | 統制・セキュリティ | 運用</summary>
    public string Layer { get; set; } = "";

    /// <summary>社内 | 現場 | 住宅 | インターネット | 通信事業者網 | Azure | AWS | GCP | オンプレ | SaaS</summary>
    public string Zone { get; set; } = "";

    public string Protocol { get; set; } = "";
    public string Detail { get; set; } = "";
    public List<string> Security { get; set; } = [];
    public List<string> ComponentRefs { get; set; } = [];
}

public sealed class BuildStep
{
    public int No { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Console { get; set; } = "";
    public string Cli { get; set; } = "";
    public string Security { get; set; } = "";
    public string? FactRef { get; set; }
}

public sealed class ControlDef
{
    public string Id { get; set; } = "";

    /// <summary>ID・認証 | データ保護 | ネットワーク | AI固有 | 監視・ログ | 運用 | 法令</summary>
    public string Layer { get; set; } = "";

    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";

    /// <summary>必須 | 推奨 | 任意</summary>
    public string Level { get; set; } = "";

    public string? FactRef { get; set; }
}

public sealed class RiskDef
{
    public string Risk { get; set; } = "";
    public string Mitigation { get; set; } = "";
}

/// <summary>導入工程のフェーズ (PoC → パイロット → 本番 → 定着)。</summary>
public sealed class PhaseDef
{
    public string Name { get; set; } = "";
    public double Months { get; set; }
    public List<RoleDef> Roles { get; set; } = [];
    public List<string> Deliverables { get; set; } = [];
}

public sealed class RoleDef
{
    public string Role { get; set; } = "";
    public double Fte { get; set; }
}

/// <summary>出典 1 件 (公開ページの一節による裏付け)。</summary>
public sealed class FactDef
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>ページ本文にそのまま載っている一節 (日本語 15〜60 文字 / 英語 8〜25 語)。</summary>
    public string Anchor { get; set; } = "";

    /// <summary>この一節が述べていること (日本語)。</summary>
    public string Ja { get; set; } = "";

    /// <summary>html (既定) | pdf | json</summary>
    public string Kind { get; set; } = "html";

    public string Date { get; set; } = "";
}

/// <summary>手動で取りに行く情報源 1 つ。</summary>
public sealed class SourceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>rss | page | pdf | azure-prices | aws-prices | frankfurter | hf-models | github-releases | giteki | json-list | page-list</summary>
    public string Kind { get; set; } = "rss";

    public string Url { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Trust { get; set; } = "";

    /// <summary>news | price | stat | reg | device | paper | model | page</summary>
    public string Group { get; set; } = "news";

    /// <summary>お知らせを絞り込む語 (空なら全件)。</summary>
    public List<string> Keywords { get; set; } = [];

    /// <summary>種類ごとの追加設定 (page-list の itemRegex、giteki の列名など)。</summary>
    public Dictionary<string, string> Params { get; set; } = [];

    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;

    public string Param(string key, string fallback = "") => Params.TryGetValue(key, out var v) ? v : fallback;
}
