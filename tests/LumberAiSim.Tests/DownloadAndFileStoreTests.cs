using System.Text;
using LumberAiSim.Core;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Tests;

public class DownloadAndFileStoreTests
{
    [Fact]
    public async Task Page_download_checks_anchors_and_records_history_with_diff()
    {
        using var tmp = new TempDir();
        var store = new FileHistoryStore(tmp.Path);
        var def = TestData.Small();
        var f = new FakeFetcher();
        f.Set(TestData.PageUrl, TestData.PageHtml());
        var t = new DateTimeOffset(2026, 10, 24, 9, 0, 0, TimeSpan.FromHours(9));
        var svc = new DownloadService(f, def, "tester") { Clock = () => t = t.AddSeconds(1) };
        var page = Analyzer.PageSources(def).Single(s => s.Kind == "page");

        var o1 = (await svc.RunAsync([page], [store])).Single();
        Assert.True(o1.Ok, o1.StoreError ?? o1.Record?.Error);
        Assert.Equal("初回", o1.Record!.Change);
        Assert.Equal(2, o1.Record.FactTotal);
        Assert.Equal(0, o1.Record.FactMissing);
        Assert.NotNull(o1.Record.ContentPath);
        Assert.EndsWith(".html", o1.Record.ContentPath);

        f.Set(TestData.PageUrl, TestData.PageHtml(withAnchor2: false));
        var o2 = (await svc.RunAsync([page], [store])).Single();
        Assert.Equal("要確認", o2.Record!.Change);
        Assert.Equal(o1.Record.Sha256, o2.Record.PrevSha256);
        var checks = await store.LoadFactChecksAsync(o2.Record);
        Assert.Contains(checks, c => c.FactId == "f2" && !c.Found && c.Nearest.Count > 0);
        var list = await store.ListDownloadsAsync(page.Id);
        Assert.Equal(2, list.Count);
        Assert.Equal(o2.Record.Key, list[0].Key);
        var latest = await store.LatestAsync(page.Id);
        Assert.Equal(o2.Record.Key, latest!.Key);
        Assert.Contains(await store.ListOperationsAsync(), op => op.Action == "手動ダウンロード");

        var book = new FactStatusBook();
        book.Update(checks, o2.Record.FetchedAt, StoreKind.File);
        Assert.True(book.NeedsReview("f2"));
        Assert.False(book.NeedsReview("f1"));
        book.Save(tmp.Path);
        Assert.True(FactStatusBook.Load(tmp.Path).NeedsReview("f2"));
    }

    [Fact]
    public async Task Azure_price_pages_are_followed_and_latest_prices_are_queryable()
    {
        using var tmp = new TempDir();
        var store = new FileHistoryStore(tmp.Path);
        var def = TestData.Small();
        var src = def.Source("azure-prices-foundry")!;
        var f = new FakeFetcher();
        var page1 = TestData.Fixture("azure-prices.json").Replace("\"NextPageLink\": null", "\"NextPageLink\": \"https://prices.azure.com/api/retail/prices?x=1&$skip=1000\"");
        f.Set(src.Url, page1, "application/json");
        f.Set("https://prices.azure.com/api/retail/prices?x=1&$skip=1000", TestData.Fixture("azure-prices.json").Replace("\"meterId\": \"m1\"", "\"meterId\": \"m9\"").Replace("5.4 inp Gl 1M Tokens", "5.5 inp Gl 1M Tokens"), "application/json");
        var svc = new DownloadService(f, def, "tester");
        var o = (await svc.RunAsync([src], [store])).Single();
        Assert.True(o.Ok, o.StoreError ?? o.Record?.Error);
        Assert.Equal(2, f.Requested.Count);
        Assert.Equal(6, o.Record!.PriceCount); // 2 ページ × 3 件 (予約は除く)
        var latest = await store.LatestPricesAsync();
        Assert.Equal(4, latest.Count); // 同じ鍵 (mini・cd) は 1 つに、5.4 inp と 5.5 inp は別
        Assert.Contains(latest, p => p.Meter == "5.5 inp Gl 1M Tokens");

        // 2 回目は価格の変化を項目にする
        f.Set(src.Url, TestData.Fixture("azure-prices.json").Replace("393.875", "400.0"), "application/json");
        var o2 = (await svc.RunAsync([src], [store])).Single();
        Assert.Equal("変化あり", o2.Record!.Change);
        Assert.Contains(o2.Payload.Items, i => i.Tag == "値上げ");
        var book = PriceBook.Create(await store.LatestPricesAsync(), null, 150, 1_000_000, 4000);
        Assert.Equal(400.0, book.Resolve(def.Component("cmp-llm-in")!).UnitPrice);
    }

    [Fact]
    public async Task Devices_stats_scenarios_and_definitions_roundtrip_in_files()
    {
        using var tmp = new TempDir();
        var store = new FileHistoryStore(tmp.Path);
        var def = TestData.Small();
        var f = new FakeFetcher();
        f.Set(def.Source("giteki")!.Url, TestData.FixtureBytes("giteki.json"), "application/json");
        f.Set(def.Source("fx")!.Url, "{\"amount\":1.0,\"base\":\"USD\",\"date\":\"2026-10-23\",\"rates\":{\"JPY\":156.8}}", "application/json");
        f.Set(def.Source("page-list-x")!.Url, "<html><body><ul><li>AM-307 センサー</li><li>EM-300TH 温湿度</li></ul></body></html>");
        f.Set(def.Source("aws-prices-iot")!.Url, TestData.FixtureBytes("aws-offer.json"), "application/json");
        var svc = new DownloadService(f, def, "tester");
        var outcomes = await svc.RunAsync([def.Source("giteki")!, def.Source("fx")!, def.Source("page-list-x")!, def.Source("aws-prices-iot")!], [store]);
        Assert.All(outcomes, o => Assert.True(o.Ok, o.StoreError ?? o.Record?.Error));
        var devices = await store.ListDevicesAsync();
        Assert.Equal(4, devices.Count);
        Assert.Contains(devices, d => d.Name == "LTE-M Button Plus" && d.Source == "技適 Web-API");
        Assert.Contains(devices, d => d.Name == "EM-300TH" && d.Source == "ページ抽出");
        var stats = await store.ListStatsAsync("USD/JPY");
        Assert.Single(stats);
        Assert.Equal(156.8, stats[0].Value);
        Assert.Equal(3, (await store.LatestPricesAsync()).Count(p => p.Provider == "aws"));

        await store.SaveDeviceAsync(new DeviceRecord { Source = "手動登録", SourceName = "手動登録", Name = "Orion 950", Vendor = "Wagner Meters", Category = "木材水分計", Operator = "t" });
        Assert.Contains(await store.ListDevicesAsync(), d => d.Name == "Orion 950");

        var s = new Scenario { Name = "保存テスト", PatternIds = ["pat-rag"], Users = 10 };
        var r = Simulator.Run(s, def, PriceBook.Default());
        var rec = new ScenarioRecord { Name = s.Name, SavedAt = DateTimeOffset.Now, Operator = "t", Cloud = "Azure", Patterns = s.PatternIds, MonthlyJpy = r.MonthlyJpy, InitialJpy = r.InitialJpy, FxUsdJpy = 150, DefinitionVersion = 1 };
        await store.SaveScenarioAsync(rec, r.ToJson(), r.Rows());
        var saved = (await store.ListScenariosAsync()).Single();
        Assert.Equal("保存テスト", saved.Name);
        var json = await store.LoadScenarioJsonAsync(saved);
        Assert.Equal(r.MonthlyJpy, SimulationResult.FromJson(json!).MonthlyJpy);

        var mgr = new DefinitionManager(tmp.Path);
        Assert.True(mgr.LoadCurrent().Version >= 1);
        var next = def.Clone();
        next.UseCases[0].Summary = "変更後";
        var applied = await mgr.ApplyAsync(def, next, "取り込み", "テスト", "t", store, null);
        Assert.Equal(2, applied.Definition.Version);
        Assert.Contains("useCases: 変更 1", applied.Record.Summary);
        var versions = await store.ListDefinitionVersionsAsync();
        Assert.Equal(2, versions.Count); // 初期 + 新版
        Assert.Equal("変更後", mgr.LoadCurrent().UseCases[0].Summary);
        var bad = def.Clone();
        bad.Patterns[0].Variants[0].Components[0].Ref = "cmp-nope";
        await Assert.ThrowsAsync<InvalidDataException>(() => mgr.ApplyAsync(applied.Definition, bad, "取り込み", "壊れた", "t", store, null));
    }

    [Fact]
    public async Task Failed_fetch_is_recorded_but_not_used_as_previous()
    {
        using var tmp = new TempDir();
        var store = new FileHistoryStore(tmp.Path);
        var def = TestData.Small();
        var src = def.Source("rss-a")!;
        var f = new FakeFetcher();
        f.Set(src.Url, "<html>Service Unavailable</html>", "text/html", 503);
        var svc = new DownloadService(f, def, "tester");
        var o = (await svc.RunAsync([src], [store])).Single();
        Assert.False(o.Ok);
        Assert.Equal("失敗", o.Record!.Change);
        Assert.Null(await store.LatestAsync(src.Id));
        f.Set(src.Url, TestData.Fixture("rss2.xml"), "application/rss+xml");
        var o2 = (await svc.RunAsync([src], [store])).Single();
        Assert.Equal("初回", o2.Record!.Change);
        Assert.Equal(3, o2.Record.ItemCount);
    }

    [Fact]
    public void Settings_roundtrip_and_bad_json_fallback()
    {
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "settings.json");
        new AppSettings { DataRoot = "X", PriceSource = "Sql", DefaultUsdJpy = 155, PersonMonthJpy = 1_500_000 }.Save(path);
        var s = AppSettings.Load(path);
        Assert.Equal("X", s.DataRoot);
        Assert.Equal("Sql", s.PriceSource);
        Assert.Equal(155, s.DefaultUsdJpy);
        File.WriteAllText(path, "{ broken", Encoding.UTF8);
        Assert.Equal("", AppSettings.Load(path).DataRoot);
        Assert.True(File.Exists(path + ".bak"));
    }
}
