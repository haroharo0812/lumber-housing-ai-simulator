using System.Text;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;

namespace LumberAiSim.Tests;

/// <summary>テスト用の小さな定義と、ネットワークを使わない取得口。</summary>
public static class TestData
{
    public const string PageUrl = "https://example.com/docs/iot-hub-pricing.html";
    public const string PdfUrl = "https://example.com/docs/guide.pdf";

    public static string PageHtml(bool withAnchor2 = true) =>
        "<!DOCTYPE html><html><head><title>IoT Hub の価格 | Example</title><script>var x = 1;</script></head><body>"
        + "<h1>IoT Hub pricing</h1><p>The S1 tier allows <b>400,000</b> messages per day per unit.</p>"
        + (withAnchor2 ? "<p>メッセージは 4 KB 単位で数えられ、超えた分は複数のメッセージとして扱われる。</p>" : "<p>メッセージの数え方は改定された。</p>")
        + "<ul><li>Free tier</li></ul></body></html>";

    public static byte[] FixtureBytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>検証に通る最小の定義 (2 パターン・部品 8・情報源 6・出典 3)。</summary>
    public static Definition Small()
    {
        var d = new Definition { Version = 1, CapturedAt = "2026-10-24" };
        foreach (var (id, name, order) in new[] { ("forest", "森林・原木", 1), ("mill", "製材・加工", 2), ("distribution", "建材流通・物流", 3), ("sales", "住宅営業・設計", 4), ("site", "施工・現場", 5), ("after", "アフター・居住", 6), ("corporate", "本社・共通", 7) })
            d.Segments.Add(new SegmentDef { Id = id, Name = name, Order = order });
        d.Facts.Add(new FactDef { Id = "f1", Url = PageUrl, Anchor = "The S1 tier allows 400,000 messages per day per unit", Ja = "S1 は 1 ユニット 40 万通/日" });
        d.Facts.Add(new FactDef { Id = "f2", Url = PageUrl, Anchor = "メッセージは 4 KB 単位で数えられ", Ja = "4 KB 単位" });
        d.Facts.Add(new FactDef { Id = "f3", Url = PdfUrl, Anchor = "guide", Ja = "PDF", Kind = "pdf" });
        d.UseCases.Add(new UseCaseDef { Id = "uc-rag", Name = "社内ナレッジ RAG", UseCase = "ナレッジ検索(RAG)", Segment = "corporate", Summary = "s", Maturity = "商用事例あり", PatternRefs = ["pat-rag"], Kpis = [new KpiDef { Name = "検索時間", TypicalEffect = "50% 減", FactRef = "f1" }] });
        d.UseCases.Add(new UseCaseDef { Id = "uc-site", Name = "現場 IoT", UseCase = "現場安全・進捗(画像/IoT)", Segment = "site", Summary = "s", Maturity = "実証段階", Iot = true, IotDeviceCategories = ["温湿度・環境センサー"], PatternRefs = ["pat-iot"] });
        d.Cases.Add(new CaseDef { Id = "case-a", Company = "A 社", Country = "日本", Segment = "corporate", UseCase = "ナレッジ検索(RAG)", Title = "RAG", Summary = "s", Year = "2025", Outcome = "o", Confidence = "確定", FactRef = "f1" });
        d.Cases.Add(new CaseDef { Id = "case-b", Company = "B Corp", Country = "米国", Segment = "site", UseCase = "現場安全・進捗(画像/IoT)", Title = "CV", Summary = "s", Year = "2024", Outcome = "o", Confidence = "推論", Iot = true, FactRef = "f2" });
        d.Technologies.Add(new TechnologyDef { Id = "tech-aoai", Name = "Azure OpenAI", Vendor = "Microsoft", Category = "LLM API", Cloud = "Azure", Prices = [new PriceDef { Item = "入力", Value = 2.0, Currency = "USD", Unit = "100万トークン", FactRef = "f1" }] });
        d.IotDevices.Add(new IotDeviceDef { Id = "iot-sensor", Name = "ENV-1", Vendor = "X", Category = "温湿度・環境センサー", Segment = "site", Connectivity = ["LTE-M"], FactRef = "f2" });
        d.Regulations.Add(new RegulationDef { Id = "reg-ai", Name = "AI 推進法", Jurisdiction = "日本", Area = "AI", Status = "施行済", KeyDates = [new KeyDate { Date = "2025-09-01", Event = "施行" }, new KeyDate { Date = "2099-01-01", Event = "将来" }], AppliesTo = ["ナレッジ検索(RAG)"], FactRefs = ["f1"] });
        d.Stats.Add(new StatDef { Id = "stat-1", Name = "着工", Value = 759000, Unit = "戸", FactRef = "f1" });
        d.Lessons.Add(new LessonDef { Id = "lesson-1", Company = "Z", Year = "2021", What = "w", Why = "y", Lesson = "l", FactRef = "f1" });

        d.Components.AddRange([
            new ComponentDef { Id = "cmp-llm-in", Name = "LLM 入力", Cloud = "Azure", Kind = "llm", Layer = "AI", Pricing = new PricingDef { Model = "per-million-tokens", Unit = "100万トークン", Usd = 2.0, PriceKey = new PriceKey { Provider = "azure", Service = "Foundry Models", Product = "GPT5", All = ["5.4", "inp", "Gl"], None = ["mini", "cd"] } } },
            new ComponentDef { Id = "cmp-llm-out", Name = "LLM 出力", Cloud = "Azure", Kind = "llm", Layer = "AI", Pricing = new PricingDef { Model = "per-million-tokens", Unit = "100万トークン", Usd = 8.0 } },
            new ComponentDef { Id = "cmp-search", Name = "AI Search", Cloud = "Azure", Kind = "search", Layer = "AI", Pricing = new PricingDef { Model = "per-hour", Unit = "時間", Usd = 0.5 } },
            new ComponentDef { Id = "cmp-entra", Name = "Entra ID", Cloud = "Azure", Kind = "identity", Layer = "統制・セキュリティ", Pricing = new PricingDef { Model = "free" } },
            new ComponentDef { Id = "cmp-er", Name = "ExpressRoute 100 Mbps", Cloud = "Azure", Kind = "network", Layer = "ネットワーク(IaaS連携)", Pricing = new PricingDef { Model = "fixed-month", Unit = "月", Jpy = 100000 } },
            new ComponentDef { Id = "cmp-iot-hub", Name = "IoT Hub S1", Cloud = "Azure", Kind = "iot-hub", Layer = "IoT・接続", Pricing = new PricingDef { Model = "per-unit-month", Unit = "ユニット", Usd = 25 } },
            new ComponentDef { Id = "cmp-sensor", Name = "環境センサー", Cloud = "IoT", Kind = "iot-device", Layer = "端末・現場", Pricing = new PricingDef { Model = "one-time", Unit = "台", Jpy = 20000 } },
            new ComponentDef { Id = "cmp-sim", Name = "LTE-M SIM", Cloud = "SaaS", Kind = "connectivity", Layer = "IoT・接続", Pricing = new PricingDef { Model = "per-device-month", Unit = "回線", Jpy = 150 } },
            new ComponentDef { Id = "cmp-ops", Name = "運用担当", Cloud = "共通", Kind = "people", Layer = "運用", Pricing = new PricingDef { Model = "per-person-month", Unit = "人月" } },
            new ComponentDef { Id = "cmp-quote", Name = "国産 LLM (見積)", Cloud = "オンプレ", Kind = "llm", Layer = "AI", Pricing = new PricingDef { Model = "quote" } },
        ]);

        d.Patterns.Add(new PatternDef
        {
            Id = "pat-rag",
            Name = "社内ナレッジ RAG",
            UseCaseRefs = ["uc-rag"],
            Summary = "RAG",
            HoursSavedPerUserPerMonth = 4,
            Assumptions = [new SizingDef { Key = "inputTokensPerQuery", Value = 1000 }, new SizingDef { Key = "outputTokensPerQuery", Value = 500 }],
            Variants =
            [
                new PatternVariant
                {
                    Cloud = "Azure",
                    Name = "Azure 版",
                    Components =
                    [
                        new ComponentRef { Ref = "cmp-llm-in", QtyRule = "tokens-in", Condition = "llm-standard|llm-high" },
                        new ComponentRef { Ref = "cmp-llm-out", QtyRule = "tokens-out" },
                        new ComponentRef { Ref = "cmp-search", QtyRule = "hours-ha" },
                        new ComponentRef { Ref = "cmp-entra", QtyRule = "fixed" },
                        new ComponentRef { Ref = "cmp-er", QtyRule = "fixed", Condition = "hybrid-100m" },
                        new ComponentRef { Ref = "cmp-ops", QtyRule = "ops-fte" },
                        new ComponentRef { Ref = "cmp-quote", QtyRule = "fixed", Condition = "llm-domestic" },
                    ],
                    Hops =
                    [
                        new Hop { Id = "h1", Kind = "user", Name = "社員", Layer = "利用者", Zone = "社内" },
                        new Hop { Id = "h2", Kind = "ai", Name = "RAG", Layer = "AI", Zone = "Azure", Protocol = "HTTPS", ComponentRefs = ["cmp-llm-in", "cmp-llm-out", "cmp-search"], Security = ["Private Link"] },
                        new Hop { Id = "h3", Kind = "identity", Name = "Entra", Layer = "統制・セキュリティ", Zone = "Azure", ComponentRefs = ["cmp-entra"] },
                        new Hop { Id = "h4", Kind = "onprem", Name = "基幹", Layer = "ネットワーク(IaaS連携)", Zone = "オンプレ", ComponentRefs = ["cmp-er"] },
                    ],
                    BuildSteps = [new BuildStep { No = 1, Title = "リソース作成", Detail = "d", Cli = "az group create", FactRef = "f1" }],
                },
            ],
            Controls = [new ControlDef { Id = "c1", Layer = "ID・認証", Title = "Entra ID + 条件付きアクセス", Detail = "d", Level = "必須", FactRef = "f1" }],
            Risks = [new RiskDef { Risk = "r", Mitigation = "m" }],
            Phases = [new PhaseDef { Name = "PoC", Months = 2, Roles = [new RoleDef { Role = "PM", Fte = 0.5 }, new RoleDef { Role = "開発", Fte = 1 }], Deliverables = ["x"] }, new PhaseDef { Name = "本番", Months = 4, Roles = [new RoleDef { Role = "開発", Fte = 1 }] }],
        });
        d.Patterns.Add(new PatternDef
        {
            Id = "pat-iot",
            Name = "現場 IoT",
            UseCaseRefs = ["uc-site"],
            Summary = "IoT",
            Iot = true,
            IotDeviceCategories = ["温湿度・環境センサー"],
            HoursSavedPerUserPerMonth = 2,
            Assumptions = [new SizingDef { Key = "messageUnitBytes", Value = 4096 }],
            Variants =
            [
                new PatternVariant
                {
                    Cloud = "Azure",
                    Name = "IoT Hub 版",
                    Components =
                    [
                        new ComponentRef { Ref = "cmp-iot-hub", QtyRule = "iot-hub-units", Condition = "iot" },
                        new ComponentRef { Ref = "cmp-sensor", QtyRule = "iot-devices:温湿度・環境センサー" },
                        new ComponentRef { Ref = "cmp-sim", QtyRule = "sims" },
                        new ComponentRef { Ref = "cmp-entra", QtyRule = "fixed" },
                        new ComponentRef { Ref = "cmp-ops", QtyRule = "ops-fte", Factor = 0.5 },
                    ],
                    Hops =
                    [
                        new Hop { Id = "h1", Kind = "site-iot", Name = "センサー", Layer = "端末・現場", Zone = "現場", ComponentRefs = ["cmp-sensor"] },
                        new Hop { Id = "h2", Kind = "connectivity", Name = "LTE-M", Layer = "IoT・接続", Zone = "通信事業者網", Protocol = "MQTT/TLS", ComponentRefs = ["cmp-sim", "cmp-iot-hub"] },
                        new Hop { Id = "h3", Kind = "identity", Name = "Entra", Layer = "統制・セキュリティ", Zone = "Azure", ComponentRefs = ["cmp-entra"] },
                    ],
                },
            ],
            Phases = [new PhaseDef { Name = "PoC", Months = 3, Roles = [new RoleDef { Role = "PM", Fte = 0.5 }] }],
        });

        d.Sources.AddRange([
            new SourceDef { Id = "rss-a", Name = "更新情報 A", Kind = "rss", Url = "https://example.com/feed.xml", Publisher = "A", Trust = "公式", Group = "news", Keywords = ["IoT", "OpenAI"] },
            new SourceDef { Id = "azure-prices-foundry", Name = "Azure 価格", Kind = "azure-prices", Url = "https://prices.azure.com/api/retail/prices?x=1", Publisher = "Microsoft", Trust = "公式 API", Group = "price" },
            new SourceDef { Id = "aws-prices-iot", Name = "AWS 価格", Kind = "aws-prices", Url = "https://pricing.us-east-1.amazonaws.com/offers/v1.0/aws/AWSIoT/current/ap-northeast-1/index.json", Publisher = "AWS", Trust = "公式", Group = "price" },
            new SourceDef { Id = "fx", Name = "為替", Kind = "frankfurter", Url = "https://api.frankfurter.dev/v1/latest?base=USD&symbols=JPY", Publisher = "ECB", Trust = "参照レート", Group = "stat" },
            new SourceDef { Id = "giteki", Name = "技適", Kind = "giteki", Url = "https://www.tele.soumu.go.jp/giteki/x", Publisher = "総務省", Trust = "公的", Group = "device" },
            new SourceDef { Id = "page-list-x", Name = "機器一覧ページ", Kind = "page-list", Url = "https://example.com/devices.html", Publisher = "X", Trust = "メーカー公式", Group = "device", Params = new() { ["itemRegex"] = @"(?<name>[A-Z]{2,4}-\d{3,4}[A-Z]{0,2})", ["category"] = "温湿度・環境センサー" } },
        ]);
        return d;
    }
}

/// <summary>URL ごとに決めた応答を返す取得口。</summary>
public sealed class FakeFetcher : IFetcher
{
    private readonly Dictionary<string, (int Status, string Type, byte[] Body)> _map = new(StringComparer.Ordinal);

    public List<string> Requested { get; } = [];

    public void Set(string url, string body, string type = "text/html; charset=utf-8", int status = 200) => _map[url] = (status, type, Encoding.UTF8.GetBytes(body));

    public void Set(string url, byte[] body, string type = "application/octet-stream", int status = 200) => _map[url] = (status, type, body);

    public Task<FetchResult> GetAsync(string url, CancellationToken ct = default)
    {
        Requested.Add(url);
        if (!_map.TryGetValue(url, out var r)) return Task.FromResult(new FetchResult(url, 404, "", [], "HTTP 404 Not Found"));
        return Task.FromResult(r.Status is >= 200 and < 300
            ? new FetchResult(url, r.Status, r.Type, r.Body, null)
            : new FetchResult(url, r.Status, r.Type, r.Body, $"HTTP {r.Status}"));
    }
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LumberAiSimTests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
