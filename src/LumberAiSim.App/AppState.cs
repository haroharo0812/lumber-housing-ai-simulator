using LumberAiSim.Core;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App;

/// <summary>
/// 画面全体で共有する状態。起動時に読むのは設定ファイルと定義 (JSON) だけで、
/// ネットワークと SQL Server には利用者がボタンを押すまで触らない (低スペック PC でもすぐ起動するように)。
/// </summary>
public sealed class AppState
{
    public AppSettings Settings { get; private set; }
    public string SettingsPath { get; }
    public Definition Definition { get; private set; }
    public DefinitionManager Definitions { get; private set; }
    public FactStatusBook Facts { get; private set; }
    public FileHistoryStore FileStore { get; private set; }

    /// <summary>構築例の入力 (⑥で編集。①の「この用途で構築例を作る」でパターンが足される)。</summary>
    public Scenario Scenario { get; set; } = new();

    public SimulationResult? LastResult { get; set; }

    /// <summary>選択中のユースケース (①と②③⑤で共有)。</summary>
    public string? UseCaseId { get; private set; }

    public event Action? DefinitionChanged;
    public event Action? SelectionChanged;
    public event Action? FactsChanged;
    public event Action? ScenarioChanged;

    /// <summary>タブを開く要求 (0 始まり)。</summary>
    public event Action<int>? NavigateRequested;

    public AppState(string? settingsPath = null)
    {
        SettingsPath = settingsPath ?? AppSettings.DefaultPath;
        Settings = AppSettings.Load(SettingsPath);
        Definitions = new DefinitionManager(Settings.EffectiveDataRoot);
        Definition = Definitions.LoadCurrent();
        Facts = FactStatusBook.Load(Settings.EffectiveDataRoot);
        FileStore = new FileHistoryStore(Settings.EffectiveDataRoot);
        UseCaseId = Definition.UseCases.FirstOrDefault()?.Id;
        Scenario.PatternIds = Definition.Patterns.Take(1).Select(p => p.Id).ToList();
        Scenario.FxUsdJpy = null;
    }

    public string DataRoot => Settings.EffectiveDataRoot;

    public string Operator => Settings.EffectiveOperator;

    /// <summary>SQL Server の保存先 (呼ぶたびに作るが、接続は使うときだけ)。</summary>
    public SqlHistoryStore SqlStore => new(Settings.ConnectionString);

    public IHistoryStore Store(StoreKind k) => k == StoreKind.File ? FileStore : SqlStore;

    public UseCaseDef? UseCase => Definition.UseCase(UseCaseId);

    public void SelectUseCase(string? id)
    {
        if (id == UseCaseId) return;
        UseCaseId = id;
        SelectionChanged?.Invoke();
    }

    public void Navigate(int tabIndex) => NavigateRequested?.Invoke(tabIndex);

    public void NotifyScenarioChanged() => ScenarioChanged?.Invoke();

    /// <summary>①から構築例へ: ユースケースのパターンをシナリオに足して⑥を開く。</summary>
    public void AddPatternsToScenario(IEnumerable<string> patternIds)
    {
        foreach (var p in patternIds)
            if (!Scenario.PatternIds.Contains(p)) Scenario.PatternIds.Add(p);
        ScenarioChanged?.Invoke();
    }

    /// <summary>設定の「単価の参照元」に従って、最新価格と為替を読み込んだ単価表を作る。読めないときは既定単価だけ。</summary>
    public async Task<(PriceBook Book, string Note)> BuildPriceBookAsync(double? overrideFx, CancellationToken ct = default)
    {
        var src = Settings.PriceSource;
        var fx = Settings.DefaultUsdJpy;
        var pm = Settings.PersonMonthJpy;
        var hc = Settings.HourlyCostJpy;
        if (src is "None") return (PriceBook.Create(null, null, fx, pm, hc, overrideFx), "単価は定義の既定値 (設定で価格表を使わない)");
        var store = Store(src == "Sql" ? StoreKind.Sql : StoreKind.File);
        try
        {
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync(ct);
            var prices = await store.LatestPricesAsync(ct);
            var stats = await store.ListStatsAsync("USD/JPY", 50, ct);
            var book = PriceBook.Create(prices, stats, fx, pm, hc, overrideFx);
            return (book, $"単価表 {prices.Count:#,0} 件 ({StoreNames.Name(store.Kind)}) ・ 為替 {book.FxUsdJpy:0.##} ({book.FxSource})");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (PriceBook.Create(null, null, fx, pm, hc, overrideFx), $"{StoreNames.Name(store.Kind)} の価格表を読めなかったため既定単価で計算: {ex.Message}");
        }
    }

    public void ReplaceDefinition(Definition d)
    {
        Definition = d;
        if (UseCaseId is null || d.UseCase(UseCaseId) is null) UseCaseId = d.UseCases.FirstOrDefault()?.Id;
        Scenario.PatternIds.RemoveAll(p => d.Pattern(p) is null);
        DefinitionChanged?.Invoke();
        SelectionChanged?.Invoke();
        ScenarioChanged?.Invoke();
    }

    public void SaveFacts()
    {
        Facts.Save(DataRoot);
        FactsChanged?.Invoke();
    }

    public void SaveSettings() => Settings.Save(SettingsPath);

    /// <summary>データフォルダや接続文字列を変えたあと、保存先と定義を読み直す。</summary>
    public void ReloadAfterSettings()
    {
        Definitions = new DefinitionManager(DataRoot);
        Facts = FactStatusBook.Load(DataRoot);
        FileStore = new FileHistoryStore(DataRoot);
        ReplaceDefinition(Definitions.LoadCurrent());
        FactsChanged?.Invoke();
    }
}
