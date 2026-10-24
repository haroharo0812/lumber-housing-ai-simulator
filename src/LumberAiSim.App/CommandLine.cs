using System.Text;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Report;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App;

/// <summary>
/// 画面を開かずに手動で実行する (コマンドから手動で実行する用。自動実行の仕組みは持たない)。
///   LumberAiSim.exe --download file|sql|both [--only id1,id2 | --group news|price|stat|reg|device|paper|model|page|all]
///   LumberAiSim.exe --simulate scenario.json [out.html]
/// 結果は標準出力に 1 行ずつ出す。終了コードは失敗件数 (0 = すべて成功)。
/// </summary>
public static class CommandLine
{
    public static List<SourceDef> AllSources(Definition d) =>
        d.Sources.Where(s => s.Enabled).Concat(Analyzer.PageSources(d)).ToList();

    public static List<SourceDef> Pick(Definition d, string? only, string? group)
    {
        var all = AllSources(d);
        if (only is not null)
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            return all.Where(s => ids.Contains(s.Id)).ToList();
        }
        return (group ?? "all") switch
        {
            "all" => all,
            "feeds" => all.Where(s => s.Group != "page").ToList(),
            var g => all.Where(s => s.Group == g).ToList(),
        };
    }

    public static int Download(AppState state, string target, string? only, string? group)
    {
        var kinds = target switch
        {
            "file" => new[] { StoreKind.File },
            "sql" => [StoreKind.Sql],
            "both" => [StoreKind.File, StoreKind.Sql],
            _ => throw new ArgumentException("--download は file / sql / both のどれか"),
        };
        var picked = Pick(state.Definition, only, group);
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine($"手動ダウンロード: {picked.Count} 件 → {string.Join(" と ", kinds.Select(StoreNames.Name))} (定義 v{state.Definition.Version})");
        using var fetcher = new HttpFetcher(state.Settings.MaxDownloadMb);
        var svc = new DownloadService(fetcher, state.Definition, state.Operator);
        var progress = new SyncProgress(Console.WriteLine);
        var outcomes = svc.RunAsync(picked, kinds.Select(state.Store).ToList(), progress).GetAwaiter().GetResult();
        foreach (var o in outcomes.Where(o => o.Payload.Checks.Count > 0).GroupBy(o => o.Source.Id).Select(g => g.First()))
            state.Facts.Update(o.Payload.Checks, o.Record!.FetchedAt, o.Store);
        state.Facts.Save(state.DataRoot);
        var failed = outcomes.Count(o => !o.Ok);
        Console.WriteLine($"終了: 成功 {outcomes.Count - failed} / 失敗 {failed} ・ 一節の不一致 {outcomes.Sum(o => o.Payload.Checks.Count(c => !c.Found))} 件 ・ 価格 {outcomes.Sum(o => o.Payload.Prices.Count):#,0} 件 ・ 機器名 {outcomes.Sum(o => o.Payload.Devices.Count):#,0} 件");
        return failed;
    }

    public static int Simulate(AppState state, string scenarioPath, string? outPath)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var scenario = Scenario.FromJson(File.ReadAllText(scenarioPath));
        var (book, note) = state.BuildPriceBookAsync(scenario.FxUsdJpy).GetAwaiter().GetResult();
        var result = Simulator.Run(scenario, state.Definition, book);
        Console.WriteLine(note);
        Console.WriteLine($"{scenario.Name}: 月額 {SimulationResult.Yen(result.MonthlyJpy)} ・ 初期 {SimulationResult.Yen(result.InitialJpy)} ・ 導入工程 {SimulationResult.Yen(result.ImplementationJpy)} ・ 部品 {result.Lines.Count}");
        foreach (var l in result.Lines) Console.WriteLine($"  {l.Layer,-14} {l.Name,-44} {l.QtyText,10} {l.Unit,-12} {SimulationResult.Yen(l.MonthlyJpy),14}  {l.PriceSource}");
        foreach (var n in result.Notes) Console.WriteLine("  ※ " + n);
        if (outPath is not null)
        {
            File.WriteAllText(outPath, HtmlReport.Write(result, state.Definition, state.Facts, state.Operator), new UTF8Encoding(false));
            Console.WriteLine("報告書: " + outPath);
        }
        return 0;
    }

    /// <summary>その場で呼ぶ IProgress (Progress&lt;T&gt; は同期コンテキストが無いと順序が崩れるため)。</summary>
    private sealed class SyncProgress(Action<string> write) : IProgress<string>
    {
        public void Report(string value) => write(value);
    }
}
