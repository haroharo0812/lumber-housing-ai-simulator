using LumberAiSim.Core.Diagram;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Report;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Tests;

public class SimulatorTests
{
    private static Scenario Base() => new()
    {
        Name = "t",
        Users = 100,
        QueriesPerUserPerDay = 10,
        PatternIds = ["pat-rag"],
        Cloud = "Azure",
        LlmTier = "標準",
        OpsFte = 1,
        HybridLink = "なし",
    };

    [Fact]
    public void Rag_costs_are_deterministic_and_follow_the_rules()
    {
        var def = TestData.Small();
        var book = PriceBook.Default(fxUsdJpy: 150, personMonthJpy: 1_000_000, hourlyCostJpy: 4000);
        var r = Simulator.Run(Base(), def, book, new DateTimeOffset(2026, 10, 24, 0, 0, 0, TimeSpan.FromHours(9)));
        // tokens-in: 100 × 10 × 21 × 1000 / 1e6 = 21 (100 万トークン) × $2 × 150 = 6,300 円
        var tin = r.Lines.Single(l => l.ComponentId == "cmp-llm-in");
        Assert.Equal(21, tin.Qty);
        Assert.Equal(6300, tin.MonthlyJpy, 3);
        // tokens-out: 10.5 × $8 × 150 = 12,600
        Assert.Equal(12600, r.Lines.Single(l => l.ComponentId == "cmp-llm-out").MonthlyJpy, 3);
        // hours-ha 単一: 730 × $0.5 × 150 = 54,750
        Assert.Equal(54750, r.Lines.Single(l => l.ComponentId == "cmp-search").MonthlyJpy, 3);
        // 運用 1 FTE × 人月
        Assert.Equal(1_000_000, r.Lines.Single(l => l.ComponentId == "cmp-ops").MonthlyJpy, 3);
        // hybrid 無し → ExpressRoute は入らない、国産 LLM (見積) も入らない
        Assert.DoesNotContain(r.Lines, l => l.ComponentId is "cmp-er" or "cmp-quote");
        Assert.Equal(6300 + 12600 + 54750 + 1_000_000, r.MonthlyJpy, 3);
        // 導入工程: PoC 2 × 1.5 + 本番 4 × 1 = 7 人月
        Assert.Equal(7, r.Phases.Sum(p => p.PersonMonths), 3);
        Assert.Equal(7_000_000, r.ImplementationJpy, 3);
        Assert.Equal(6, r.ImplementationMonths, 3);
        // 効果: 100 人 × 4 時間 × 4,000 円 = 1,600,000/月 → 回収 7,000,000 / (1,600,000 − 1,073,650)
        Assert.Equal(1_600_000, r.BenefitJpyPerMonth, 3);
        Assert.NotNull(r.PaybackMonths);
        Assert.InRange(r.PaybackMonths!.Value, 13.2, 13.4);
        Assert.Contains("reg-ai", r.RegulationIds);
        Assert.Contains("case-a", r.CaseIds);
        Assert.DoesNotContain("case-b", r.CaseIds);
        Assert.Contains(r.Controls, c => c.Level == "必須");
        // 同じ入力なら同じ結果
        var r2 = Simulator.Run(Base(), def, book, r.At);
        Assert.Equal(r.ToJson(), r2.ToJson());
    }

    [Fact]
    public void Conditions_switch_components()
    {
        var def = TestData.Small();
        var book = PriceBook.Default();
        var s = Base();
        s.HybridLink = "専用線 100Mbps";
        s.Availability = "冗長";
        s.LlmTier = "国産";
        var r = Simulator.Run(s, def, book);
        Assert.Contains(r.Lines, l => l.ComponentId == "cmp-er" && l.MonthlyJpy == 100000);
        Assert.DoesNotContain(r.Lines, l => l.ComponentId == "cmp-llm-in"); // 標準/高性能のときだけ
        Assert.Contains(r.Lines, l => l.ComponentId == "cmp-quote" && l.IsQuote && l.MonthlyJpy == 0);
        Assert.Contains(r.Notes, n => n.Contains("要見積", StringComparison.Ordinal));
        Assert.Equal(730 * 2, r.Lines.Single(l => l.ComponentId == "cmp-search").Qty);
        Assert.True(Simulator.ConditionMet("hybrid-100m|llm-local", s));
        Assert.False(Simulator.ConditionMet("hybrid-vpn", s));
        Assert.True(Simulator.ConditionMet("hybrid & redundant", s));
        Assert.True(Simulator.ConditionMet("crm:Salesforce", s));
        Assert.False(Simulator.ConditionMet("crm:kintone", s));
    }

    [Fact]
    public void Iot_pattern_counts_devices_units_and_sims_and_merges_shared_components()
    {
        var def = TestData.Small();
        var book = PriceBook.Default(fxUsdJpy: 100);
        var s = Base();
        s.PatternIds = ["pat-rag", "pat-iot"];
        s.IotDevices["温湿度・環境センサー"] = 1000;
        s.IotIntervalSec = 60;          // 1,440 通/日/台 → 1,440,000 通/日
        s.IotMessageBytes = 6000;        // 4 KB 単位で 2 通に数える → 2,880,000 通/日 → S1 (40 万/日) で 8 ユニット
        var r = Simulator.Run(s, def, book);
        Assert.Equal(1000, r.Lines.Single(l => l.ComponentId == "cmp-sensor").Qty);
        Assert.Equal(20_000_000, r.Lines.Single(l => l.ComponentId == "cmp-sensor").InitialJpy);
        Assert.Equal(0, r.Lines.Single(l => l.ComponentId == "cmp-sensor").MonthlyJpy);
        Assert.Equal(8, r.Lines.Single(l => l.ComponentId == "cmp-iot-hub").Qty);
        Assert.Equal(8 * 25 * 100, r.Lines.Single(l => l.ComponentId == "cmp-iot-hub").MonthlyJpy);
        Assert.Equal(150_000, r.Lines.Single(l => l.ComponentId == "cmp-sim").MonthlyJpy);
        // 共有部品 (identity) は 1 行、運用 (people) は 1 + 0.5 で合算
        Assert.Single(r.Lines, l => l.ComponentId == "cmp-entra");
        Assert.Equal(1.5, r.Lines.Single(l => l.ComponentId == "cmp-ops").Qty);
        Assert.Equal(2, r.Lines.Single(l => l.ComponentId == "cmp-ops").PatternIds.Count);
        Assert.Contains("iot-sensor", r.IotDeviceIds);
        Assert.Equal(2, r.Patterns.Count);
        // フェーズは名前で合流 (PoC は max 月数、人月は合算)
        var poc = r.Phases.Single(p => p.Name == "PoC");
        Assert.Equal(3, poc.Months);
        Assert.Equal(2 * 1.5 + 3 * 0.5, poc.PersonMonths, 3);
    }

    [Fact]
    public void Price_book_prefers_downloaded_price_and_converts_currency()
    {
        var def = TestData.Small();
        var prices = PriceParsers.ParseAzure(TestData.FixtureBytes("azure-prices.json"));
        foreach (var p in prices) p.FetchedAt = new DateTimeOffset(2026, 10, 24, 0, 0, 0, TimeSpan.Zero);
        var stats = new List<StatRecord> { new() { Series = "USD/JPY", Value = 156.8, Period = "2026-10-23", FetchedAt = DateTimeOffset.Now } };
        var book = PriceBook.Create(prices, stats, 150, 1_200_000, 4000);
        Assert.Equal(156.8, book.FxUsdJpy);
        Assert.Contains("ECB", book.FxSource);
        var comp = def.Component("cmp-llm-in")!;
        var resolved = book.Resolve(comp);
        Assert.True(resolved.FromDownload);
        Assert.Equal(393.875, resolved.UnitPrice);          // "5.4 inp Gl" (mini と cd は除外)
        Assert.Equal("JPY", resolved.Currency);
        Assert.Equal(393.875, resolved.UnitPriceJpy);
        var usd = book.Resolve(def.Component("cmp-llm-out")!);
        Assert.False(usd.FromDownload);
        Assert.Equal(8 * 156.8, usd.UnitPriceJpy, 6);
        var over = PriceBook.Create(prices, stats, 150, 1_200_000, 4000, overrideFx: 140);
        Assert.Equal(140, over.FxUsdJpy);
    }

    [Fact]
    public void Diagram_report_and_json_roundtrip_work()
    {
        var def = TestData.Small();
        var s = Base();
        s.PatternIds = ["pat-rag", "pat-iot"];
        s.IotDevices["温湿度・環境センサー"] = 10;
        s.HybridLink = "専用線 100Mbps";
        var r = Simulator.Run(s, def, PriceBook.Default());
        var scene = ArchitectureLayout.Build(r, def);
        Assert.True(scene.Width >= 820 && scene.Height > 200);
        Assert.Contains(scene.Shapes.OfType<BoxShape>(), b => b.HopId == "pat-rag:h2");
        Assert.Contains(scene.Shapes.OfType<ChipShape>(), c => c.Text.StartsWith("月額", StringComparison.Ordinal));
        Assert.Contains(scene.Shapes.OfType<BoxShape>(), b => b.Dashed && b.HopId == "pat-rag:h3");
        System.Xml.Linq.XDocument.Parse(SvgWriter.Write(scene));
        var html = HtmlReport.Write(r, def, new Core.FactStatusBook(), "tester");
        Assert.Contains("target=\"_blank\" rel=\"noopener\"", html);
        Assert.Contains("ExpressRoute 100 Mbps", html);
        Assert.Contains("ENV-1", html);
        Assert.Contains("AI 推進法", html);
        Assert.Contains("[f1]", html);
        var back = SimulationResult.FromJson(r.ToJson());
        Assert.Equal(r.MonthlyJpy, back.MonthlyJpy);
        Assert.Equal(r.Lines.Count, back.Lines.Count);
        Assert.Equal(10, back.Input.IotDeviceCount("温湿度・環境センサー"));
        Assert.Equal(r.Rows().Count, r.Lines.Count);
    }

    [Fact]
    public void Yen_and_man_formatting_round_away_from_zero()
    {
        Assert.Equal("¥1", SimulationResult.Yen(0.5));
        Assert.Equal("¥1,234,568", SimulationResult.Yen(1234567.5));
        Assert.Equal("123 万円", SimulationResult.Man(1_234_567));
        Assert.Equal("1.2 億円", SimulationResult.Man(123_456_789));
    }
}
