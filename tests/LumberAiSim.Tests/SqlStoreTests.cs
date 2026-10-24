using LumberAiSim.Core;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;
using Microsoft.Data.SqlClient;

namespace LumberAiSim.Tests;

/// <summary>この PC の SQL Server Express (.\SQLEXPRESS) に検証用 DB を作って確かめる。つながらなければ飛ばす。</summary>
public sealed class SqlFixture : IDisposable
{
    public const string Db = "LumberAiSimTestDb";
    public string? ConnectionString { get; }
    public string? SkipReason { get; }

    public SqlFixture()
    {
        var cs = $@"Server=.\SQLEXPRESS;Database={Db};Integrated Security=true;TrustServerCertificate=true;Connect Timeout=5;";
        try
        {
            Drop(cs);
            ConnectionString = cs;
        }
        catch (SqlException ex)
        {
            SkipReason = "SQL Server に接続できない: " + ex.Message;
        }
    }

    private static void Drop(string cs)
    {
        var master = new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" };
        using var cn = new SqlConnection(master.ConnectionString);
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"IF DB_ID('{Db}') IS NOT NULL BEGIN ALTER DATABASE [{Db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Db}]; END";
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        if (ConnectionString is null) return;
        SqlConnection.ClearAllPools();
        try
        {
            Drop(ConnectionString);
        }
        catch (SqlException)
        {
        }
    }
}

[CollectionDefinition("sql")]
public class SqlCollection : ICollectionFixture<SqlFixture>;

[Collection("sql")]
public class SqlStoreTests(SqlFixture fx)
{
    private SqlHistoryStore? Store() => fx.ConnectionString is null ? null : new SqlHistoryStore(fx.ConnectionString);

    [Fact]
    public async Task Schema_download_prices_devices_stats_roundtrip()
    {
        var store = Store();
        if (store is null) return; // SQL Server が無い環境では確かめない
        await store.EnsureReadyAsync();
        await store.EnsureReadyAsync();
        Assert.Contains("あり", await store.TestAsync());

        var def = TestData.Small();
        var f = new FakeFetcher();
        f.Set(TestData.PageUrl, TestData.PageHtml(withAnchor2: false));
        f.Set(def.Source("azure-prices-foundry")!.Url, TestData.Fixture("azure-prices.json"), "application/json");
        f.Set(def.Source("giteki")!.Url, TestData.FixtureBytes("giteki.json"), "application/json");
        f.Set(def.Source("fx")!.Url, "{\"amount\":1.0,\"base\":\"USD\",\"date\":\"2026-10-23\",\"rates\":{\"JPY\":156.8}}", "application/json");
        var t = DateTimeOffset.Now;
        var svc = new DownloadService(f, def, "tester") { Clock = () => t = t.AddSeconds(1) };
        var page = Analyzer.PageSources(def).Single(s => s.Kind == "page");
        var outcomes = await svc.RunAsync([page, def.Source("azure-prices-foundry")!, def.Source("giteki")!, def.Source("fx")!], [store]);
        Assert.All(outcomes, o => Assert.True(o.StoreError is null, o.StoreError));
        var pageRec = outcomes[0].Record!;
        Assert.Equal("要確認", pageRec.Change);
        Assert.Equal(StoreKind.Sql, pageRec.Store);
        var body = await store.LoadContentAsync(pageRec);
        Assert.Equal(TestData.PageHtml(withAnchor2: false), System.Text.Encoding.UTF8.GetString(body!));
        Assert.Contains(await store.LoadFactChecksAsync(pageRec), c => c.FactId == "f2" && !c.Found);

        var prices = await store.LatestPricesAsync();
        Assert.Equal(3, prices.Count);
        Assert.Contains(prices, p => p.Meter == "5.4 inp Gl 1M Tokens" && p.Price == 393.875);
        var devices = await store.ListDevicesAsync();
        Assert.Equal(2, devices.Count);
        Assert.Contains(devices, d => d.Name == "SORACOM GPS マルチユニット" && d.CertNo == "001-A12345");
        await store.SaveDeviceAsync(new DeviceRecord { Source = "手動登録", SourceName = "手動登録", Name = "Orion 950", Vendor = "Wagner", Category = "木材水分計", Operator = "t" });
        Assert.Equal(3, (await store.ListDevicesAsync()).Count);
        var stats = await store.ListStatsAsync("USD/JPY");
        Assert.Single(stats);
        Assert.Equal(156.8, stats[0].Value);

        // 2 回目の価格: 変化を記録し、最新値だけが LatestPrices に残る
        f.Set(def.Source("azure-prices-foundry")!.Url, TestData.Fixture("azure-prices.json").Replace("393.875", "410.5"), "application/json");
        var o2 = (await svc.RunAsync([def.Source("azure-prices-foundry")!], [store])).Single();
        Assert.Equal("変化あり", o2.Record!.Change);
        Assert.Equal(1, o2.Record.PriceChangedCount);
        var latest = await store.LatestPricesAsync();
        Assert.Equal(3, latest.Count);
        Assert.Contains(latest, p => p.Meter == "5.4 inp Gl 1M Tokens" && p.Price == 410.5 && p.PrevPrice == 393.875);
        Assert.Contains(await store.ListOperationsAsync(), o => o.Action == "手動ダウンロード");
    }

    [Fact]
    public async Task Scenarios_and_definition_versions_roundtrip()
    {
        var store = Store();
        if (store is null) return;
        await store.EnsureReadyAsync();
        var def = TestData.Small();
        var s = new Scenario { Name = "SQL 保存 " + Guid.NewGuid().ToString("N")[..6], PatternIds = ["pat-rag", "pat-iot"], Users = 50 };
        s.IotDevices["温湿度・環境センサー"] = 20;
        var r = Simulator.Run(s, def, PriceBook.Default());
        var rec = new ScenarioRecord { Name = s.Name, SavedAt = DateTimeOffset.Now, Operator = "t", Cloud = "Azure", Patterns = s.PatternIds, MonthlyJpy = r.MonthlyJpy, InitialJpy = r.InitialJpy, FxUsdJpy = 150, DefinitionVersion = 1, Note = "n" };
        await store.SaveScenarioAsync(rec, r.ToJson(), r.Rows());
        var saved = (await store.ListScenariosAsync()).First(x => x.Name == s.Name);
        Assert.Equal(Math.Round(r.MonthlyJpy), saved.MonthlyJpy);
        var back = SimulationResult.FromJson((await store.LoadScenarioJsonAsync(saved))!);
        Assert.Equal(r.Lines.Count, back.Lines.Count);

        await using (var cn = new SqlConnection(fx.ConnectionString))
        {
            await cn.OpenAsync();
            await using var cmd = cn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM dbo.t_scenario_component WHERE scenario_id = @id";
            cmd.Parameters.AddWithValue("@id", long.Parse(saved.Key));
            Assert.Equal(r.Lines.Count, (int)(await cmd.ExecuteScalarAsync())!);
        }

        using var tmp = new TempDir();
        var mgr = new DefinitionManager(tmp.Path);
        var next = def.Clone();
        next.Patterns[0].Summary = "SQL へ";
        var applied = await mgr.ApplyAsync(def, next, "取り込み", "SQL テスト", "t", new FileHistoryStore(tmp.Path), store);
        Assert.Empty(applied.StoreErrors);
        var versions = await store.ListDefinitionVersionsAsync();
        Assert.Contains(versions, v => v.Version == 2 && v.Action == "取り込み");
        Assert.Contains("SQL へ", await store.LoadDefinitionJsonAsync(versions.First(v => v.Version == 2)));
    }

    [Fact]
    public void Gzip_roundtrip()
    {
        var data = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("日本語と English ", 1000)));
        var z = SqlHistoryStore.Gzip(data);
        Assert.True(z.Length < data.Length / 5);
        Assert.Equal(data, SqlHistoryStore.Gunzip(z));
    }
}
