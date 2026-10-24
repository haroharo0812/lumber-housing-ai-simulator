using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using LumberAiSim.App.Controls;
using LumberAiSim.Core.Diagram;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Report;
using LumberAiSim.Core.Simulation;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ⑥構築例シミュレーション: 会社の規模・既存 IT・構築の選択 (クラウド・LLM の水準・パターン・IoT 台数・オンプレ接続) を入れて計算し、
/// 構成図・部品表 (単価の出所つき)・費用・導入工程・効果試算・対策・リスク・規制・事例・IoT 機器候補を出す。
/// 保存 (ファイル / SQL Server)・読み込み・比較・HTML 報告書・PNG/SVG 出力ができる。
/// </summary>
public sealed class SimulationTab : UserControl
{
    private readonly AppState _state;

    // 入力
    private readonly TextBox _name = Ui.Text("", 260);
    private readonly NumericUpDown _employees = Ui.Number(3000, 1, 1_000_000);
    private readonly NumericUpDown _houses = Ui.Number(8000, 0, 1_000_000);
    private readonly NumericUpDown _sales = Ui.Number(2000, 0, 1_000_000);
    private readonly NumericUpDown _offices = Ui.Number(60, 0, 100_000);
    private readonly NumericUpDown _showrooms = Ui.Number(80, 0, 100_000);
    private readonly NumericUpDown _warehouses = Ui.Number(10, 0, 100_000);
    private readonly NumericUpDown _factories = Ui.Number(6, 0, 100_000);
    private readonly NumericUpDown _sites = Ui.Number(1500, 0, 1_000_000);
    private readonly ComboBox _core = Ui.Combo(Scenario.CoreSystems, 130);
    private readonly ComboBox _crm = Ui.Combo(Scenario.Crms, 130);
    private readonly ComboBox _m365 = Ui.Combo(Scenario.M365Plans, 90);
    private readonly ComboBox _existing = Ui.Combo(Scenario.ExistingClouds, 90);
    private readonly ComboBox _cloud = Ui.Combo(Scenario.Clouds, 110);
    private readonly ComboBox _llm = Ui.Combo(Scenario.LlmTiers, 110);
    private readonly CheckedListBox _patterns = new() { CheckOnClick = true, Height = 190, Width = 330, Font = Ui.Base, IntegralHeight = false };
    private readonly NumericUpDown _users = Ui.Number(500, 1, 1_000_000);
    private readonly NumericUpDown _queries = Ui.Number(8, 0, 1000, 1);
    private readonly NumericUpDown _docs = Ui.Number(2000, 0, 10_000_000);
    private readonly NumericUpDown _pages = Ui.Number(10, 1, 10_000);
    private readonly NumericUpDown _images = Ui.Number(500, 0, 10_000_000);
    private readonly TableLayoutPanel _iotTable = new() { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };
    private readonly Dictionary<string, NumericUpDown> _iotCounts = [];
    private readonly NumericUpDown _iotInterval = Ui.Number(300, 1, 86400);
    private readonly NumericUpDown _iotBytes = Ui.Number(1024, 16, 262144);
    private readonly ComboBox _availability = Ui.Combo(Scenario.Availabilities, 90);
    private readonly CheckBox _residency = new() { Text = "データは日本国内に置く", Checked = true, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private readonly ComboBox _hybrid = Ui.Combo(Scenario.HybridLinks, 140);
    private readonly NumericUpDown _gpu = Ui.Number(0, 0, 1000);
    private readonly NumericUpDown _ops = Ui.Number(1, 0, 100, 1);
    private readonly TextBox _fx = Ui.Text("", 90);
    private readonly TextBox _hours = Ui.Text("", 90);
    private readonly TextBox _note = Ui.Text("", 260);

    // 出力
    private readonly DiagramCanvas _canvas = new();
    private readonly Panel _canvasHost = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
    private readonly TextBox _hopDetail = Ui.ReadOnlyText();
    private readonly ListView _lines = Ui.List(("層", 110), ("部品", 260), ("クラウド", 60), ("数量", 90), ("単位", 100), ("単価", 150), ("月額 (円)", 110), ("初期 (円)", 100), ("数量の決め方", 130), ("単価の出所", 420));
    private readonly TextBox _summary = Ui.ReadOnlyText();
    private readonly ListView _phases = Ui.List(("フェーズ", 130), ("期間 (月)", 70), ("人月", 60), ("費用 (円)", 110), ("役割 (FTE)", 300), ("成果物", 400));
    private readonly ListView _controls = Ui.List(("水準", 50), ("層", 110), ("対策", 260), ("内容", 600));
    private readonly ListView _risks = Ui.List(("リスク", 420), ("手当て", 600));
    private readonly ListView _regs = Ui.List(("規制・制度", 320), ("区分", 80), ("状況", 100), ("次の期日", 90), ("含意", 560));
    private readonly ListView _cases = Ui.List(("企業", 150), ("国", 60), ("用途", 150), ("題名", 300), ("効果 (公表)", 300), ("確からしさ", 70));
    private readonly ListView _devices = Ui.List(("カテゴリ", 140), ("製品", 180), ("メーカー", 130), ("測るもの", 200), ("通信", 120), ("クラウド連携", 220), ("価格", 110), ("国内入手", 80));
    private readonly ListView _compare = Ui.List(("項目", 220));
    private readonly Label _status = Ui.Note("");
    private readonly List<SimulationResult> _compareSet = [];
    private SimulationResult? _result;

    public SimulationTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _fx.PlaceholderText = "空 = 最新/既定";
        _hours.PlaceholderText = "空 = 既定";
        _canvas.HopClicked += ShowHop;
        _lines.DoubleClick += (_, _) =>
        {
            if (_lines.SelectedItems.Count == 1 && _lines.SelectedItems[0].Tag is CostLine l && _state.Definition.Component(l.ComponentId)?.Pricing.FactRef is { } fr && _state.Definition.Fact(fr) is { } f) Ui.Open(f.Url);
        };
        _cases.DoubleClick += (_, _) =>
        {
            if (_cases.SelectedItems.Count == 1 && _cases.SelectedItems[0].Tag is CaseDef c && _state.Definition.Fact(c.FactRef) is { } f) Ui.Open(f.Url);
        };
        _devices.DoubleClick += (_, _) =>
        {
            if (_devices.SelectedItems.Count == 1 && _devices.SelectedItems[0].Tag is IotDeviceDef d && d.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(d.Url);
        };

        // ---- 左: 入力 ----
        var left = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(4) };
        var patternBox = new Panel { AutoSize = true };
        patternBox.Controls.Add(_patterns);
        _iotTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _iotTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var g4 = Ui.Group("④ 可用性・データ所在・オンプレ接続 (IaaS 連携)・GPU・運用", Ui.Form(
            ("可用性", _availability), ("", _residency), ("オンプレ基幹との接続", _hybrid), ("GPU ノード数", _gpu), ("運用人員 (FTE)", _ops),
            ("為替 (1 USD = ? JPY)", _fx), ("削減時間 (時間/人/月)", _hours), ("メモ", _note)));
        var g3 = Ui.Group("③ IoT (カテゴリ別の台数)", Stack(_iotTable, Ui.Form(("送信間隔 (秒)", _iotInterval), ("1 通の大きさ (バイト)", _iotBytes))));
        var g2 = Ui.Group("② 構築の選択", Stack(Ui.Form(("クラウド", _cloud), ("LLM の水準", _llm)), Ui.Label("パターン (複数可)", bold: true), patternBox,
            Ui.Form(("AI 利用者数", _users), ("1 人 1 日の問合せ", _queries), ("文書 (件/月)", _docs), ("1 文書の頁数", _pages), ("画像 (枚/日)", _images))));
        var g1 = Ui.Group("① 会社プロファイル", Ui.Form(
            ("構築例の名前", _name), ("従業員数", _employees), ("年間引渡戸数", _houses), ("建材流通売上 (億円)", _sales), ("営業所", _offices), ("展示場", _showrooms),
            ("物流センター", _warehouses), ("工場 (製材・プレカット)", _factories), ("同時進行の現場", _sites), ("基幹システム", _core), ("CRM", _crm), ("Microsoft 365", _m365), ("既存クラウド", _existing)));
        // Dock=Top は後から追加したものほど上に来るので逆順に足す
        left.Controls.Add(g4);
        left.Controls.Add(g3);
        left.Controls.Add(g2);
        left.Controls.Add(g1);

        var actions = Ui.Bar(
            Ui.Button("計算する", async (_, _) => await RunAsync()),
            Ui.Button("ファイルへ保存", async (_, _) => await SaveAsync(StoreKind.File)),
            Ui.Button("SQL Server へ保存", async (_, _) => await SaveAsync(StoreKind.Sql)),
            Ui.Button("保存した構築例を読む", async (_, _) => await LoadAsync()),
            Ui.Button("HTML 報告書", (_, _) => ExportHtml()),
            Ui.Button("PNG", (_, _) => ExportImage(false)),
            Ui.Button("SVG", (_, _) => ExportImage(true)),
            Ui.Button("図をコピー", (_, _) => CopyImage()),
            Ui.Button("比較に追加", (_, _) => AddCompare()),
            Ui.Button("比較を消す", (_, _) => { _compareSet.Clear(); FillCompare(); }),
            _status);

        // ---- 右: 出力 ----
        _canvasHost.Controls.Add(_canvas);
        var zoomBar = Ui.Bar(Ui.Label("図の倍率"),
            Ui.Button("−", (_, _) => _canvas.Zoom -= 0.1f), Ui.Button("100%", (_, _) => _canvas.Zoom = 1f), Ui.Button("+", (_, _) => _canvas.Zoom += 0.1f),
            Ui.Note("箱をクリックすると部品と費用の内訳"));
        var diagramSplit = Ui.Split(Orientation.Horizontal, 0.74f);
        var canvasPanel = new Panel { Dock = DockStyle.Fill };
        canvasPanel.Controls.Add(_canvasHost);
        canvasPanel.Controls.Add(zoomBar);
        diagramSplit.Panel1.Controls.Add(canvasPanel);
        diagramSplit.Panel2.Controls.Add(_hopDetail);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };
        tabs.TabPages.Add(Page("構成図", diagramSplit));
        tabs.TabPages.Add(Page("部品表 (単価の出所つき)", _lines));
        tabs.TabPages.Add(Page("費用・効果のまとめ", _summary));
        tabs.TabPages.Add(Page("導入工程と体制", _phases));
        tabs.TabPages.Add(Page("セキュリティ対策", _controls));
        tabs.TabPages.Add(Page("リスク", _risks));
        tabs.TabPages.Add(Page("規制・制度", _regs));
        tabs.TabPages.Add(Page("先行企業事例", _cases));
        tabs.TabPages.Add(Page("IoT 機器候補", _devices));
        tabs.TabPages.Add(Page("比較", _compare));

        var split = Ui.Split(Orientation.Vertical, 0.3f);
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(tabs);
        Controls.Add(split);
        Controls.Add(actions);

        _state.DefinitionChanged += () => { FillPatterns(); FillIotCategories(); };
        _state.ScenarioChanged += LoadFromScenario;
        FillPatterns();
        FillIotCategories();
        LoadFromScenario();
        _summary.Text = "左の入力を整えて「計算する」。費用は公表価格 (定義の既定単価、または⑦でダウンロードした最新の価格表) × 入力した規模の試算。\r\n単価の参照元 (ファイル / SQL Server / 使わない) は⑩設定で選ぶ。";
    }

    private static TabPage Page(string title, Control c)
    {
        var p = new TabPage(title) { UseVisualStyleBackColor = true };
        p.Controls.Add(c);
        return p;
    }

    private static Panel Stack(params Control[] controls)
    {
        var p = new Panel { AutoSize = true, Dock = DockStyle.Top };
        foreach (var c in controls.Reverse())
        {
            c.Dock = DockStyle.Top;
            p.Controls.Add(c);
        }
        return p;
    }

    private void FillPatterns()
    {
        _patterns.Items.Clear();
        foreach (var p in _state.Definition.Patterns)
            _patterns.Items.Add(new PatternItem(p), _state.Scenario.PatternIds.Contains(p.Id));
    }

    private sealed record PatternItem(PatternDef Pattern)
    {
        public override string ToString() => $"{Pattern.Name}{(Pattern.Iot ? " [IoT]" : "")} ({string.Join("/", Pattern.Variants.Select(v => v.Cloud))})";
    }

    private void FillIotCategories()
    {
        _iotTable.Controls.Clear();
        _iotCounts.Clear();
        var cats = _state.Definition.Patterns.SelectMany(p => p.IotDeviceCategories)
            .Concat(_state.Definition.IotDevices.Select(d => d.Category))
            .Concat(_state.Scenario.IotDevices.Keys)
            .Where(c => c.Length > 0).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
        foreach (var c in cats)
        {
            var n = Ui.Number(_state.Scenario.IotDeviceCount(c), 0, 10_000_000);
            _iotCounts[c] = n;
            _iotTable.Controls.Add(new Label { Text = c, AutoSize = true, Font = Ui.Base, Margin = new Padding(3, 8, 6, 3) });
            _iotTable.Controls.Add(n);
        }
        if (cats.Count == 0) _iotTable.Controls.Add(Ui.Note("定義に IoT 機器カテゴリが無い"));
    }

    /// <summary>共有シナリオ → 画面。</summary>
    private void LoadFromScenario()
    {
        var s = _state.Scenario;
        _name.Text = s.Name;
        _employees.Value = Math.Clamp(s.Employees, 1, 1_000_000);
        _houses.Value = Math.Clamp(s.AnnualHouses, 0, 1_000_000);
        _sales.Value = (decimal)Math.Clamp(s.MaterialSalesBillionJpy, 0, 1_000_000);
        _offices.Value = Math.Clamp(s.Offices, 0, 100_000);
        _showrooms.Value = Math.Clamp(s.Showrooms, 0, 100_000);
        _warehouses.Value = Math.Clamp(s.Warehouses, 0, 100_000);
        _factories.Value = Math.Clamp(s.Factories, 0, 100_000);
        _sites.Value = Math.Clamp(s.ActiveSites, 0, 1_000_000);
        Select(_core, s.CoreSystem);
        Select(_crm, s.Crm);
        Select(_m365, s.M365Plan);
        Select(_existing, s.ExistingCloud);
        Select(_cloud, s.Cloud);
        Select(_llm, s.LlmTier);
        for (var i = 0; i < _patterns.Items.Count; i++)
            _patterns.SetItemChecked(i, _patterns.Items[i] is PatternItem pi && s.PatternIds.Contains(pi.Pattern.Id));
        _users.Value = Math.Clamp(s.Users, 1, 1_000_000);
        _queries.Value = (decimal)Math.Clamp(s.QueriesPerUserPerDay, 0, 1000);
        _docs.Value = Math.Clamp(s.DocumentsPerMonth, 0, 10_000_000);
        _pages.Value = Math.Clamp(s.PagesPerDoc, 1, 10_000);
        _images.Value = Math.Clamp(s.ImagesPerDay, 0, 10_000_000);
        foreach (var (cat, n) in _iotCounts) n.Value = Math.Clamp(s.IotDeviceCount(cat), 0, 10_000_000);
        foreach (var cat in s.IotDevices.Keys.Where(k => !_iotCounts.ContainsKey(k)).ToList())
        {
            FillIotCategories();
            break;
        }
        _iotInterval.Value = Math.Clamp(s.IotIntervalSec, 1, 86400);
        _iotBytes.Value = Math.Clamp(s.IotMessageBytes, 16, 262144);
        Select(_availability, s.Availability);
        _residency.Checked = s.ResidencyJapan;
        Select(_hybrid, s.HybridLink);
        _gpu.Value = Math.Clamp(s.GpuNodes, 0, 1000);
        _ops.Value = (decimal)Math.Clamp(s.OpsFte, 0, 100);
        _fx.Text = s.FxUsdJpy?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        _hours.Text = s.HoursSavedPerUserPerMonth?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        _note.Text = s.Note;
    }

    private static void Select(ComboBox cb, string value)
    {
        var i = cb.Items.IndexOf(value);
        cb.SelectedIndex = i < 0 ? 0 : i;
    }

    /// <summary>画面 → 共有シナリオ。</summary>
    private Scenario ReadScenario()
    {
        var s = _state.Scenario;
        s.Name = _name.Text.Trim().Length == 0 ? "新しい構築例" : _name.Text.Trim();
        s.Employees = (int)_employees.Value;
        s.AnnualHouses = (int)_houses.Value;
        s.MaterialSalesBillionJpy = (double)_sales.Value;
        s.Offices = (int)_offices.Value;
        s.Showrooms = (int)_showrooms.Value;
        s.Warehouses = (int)_warehouses.Value;
        s.Factories = (int)_factories.Value;
        s.ActiveSites = (int)_sites.Value;
        s.CoreSystem = (string)_core.SelectedItem!;
        s.Crm = (string)_crm.SelectedItem!;
        s.M365Plan = (string)_m365.SelectedItem!;
        s.ExistingCloud = (string)_existing.SelectedItem!;
        s.Cloud = (string)_cloud.SelectedItem!;
        s.LlmTier = (string)_llm.SelectedItem!;
        s.PatternIds = _patterns.CheckedItems.Cast<PatternItem>().Select(p => p.Pattern.Id).ToList();
        s.Users = (int)_users.Value;
        s.QueriesPerUserPerDay = (double)_queries.Value;
        s.DocumentsPerMonth = (int)_docs.Value;
        s.PagesPerDoc = (int)_pages.Value;
        s.ImagesPerDay = (int)_images.Value;
        s.IotDevices = _iotCounts.Where(kv => kv.Value.Value > 0).ToDictionary(kv => kv.Key, kv => (int)kv.Value.Value);
        s.IotIntervalSec = (int)_iotInterval.Value;
        s.IotMessageBytes = (int)_iotBytes.Value;
        s.Availability = (string)_availability.SelectedItem!;
        s.ResidencyJapan = _residency.Checked;
        s.HybridLink = (string)_hybrid.SelectedItem!;
        s.GpuNodes = (int)_gpu.Value;
        s.OpsFte = (double)_ops.Value;
        s.FxUsdJpy = double.TryParse(_fx.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fx) && fx > 0 ? fx : null;
        s.HoursSavedPerUserPerMonth = double.TryParse(_hours.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && h >= 0 ? h : null;
        s.Note = _note.Text.Trim();
        return s;
    }

    private async Task RunAsync()
    {
        var s = ReadScenario();
        if (s.PatternIds.Count == 0)
        {
            Ui.Info(this, "構築例", "パターンを 1 つ以上選ぶ。");
            return;
        }
        try
        {
            Cursor = Cursors.WaitCursor;
            _status.Text = "単価表を読んでいます…";
            var (book, note) = await _state.BuildPriceBookAsync(s.FxUsdJpy);
            var result = Simulator.Run(s, _state.Definition, book);
            ShowResult(result, note);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "計算できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    public void ShowResult(SimulationResult r, string priceNote)
    {
        _result = r;
        _state.LastResult = r;
        var d = _state.Definition;
        _canvas.Scene = ArchitectureLayout.Build(r, d);
        _hopDetail.Text = "図の箱をクリックすると、その箱の部品と月額の内訳を出す。";
        _status.Text = $"{priceNote} ・ 月額 {Ui.Yen(r.MonthlyJpy)} ・ 初期 {Ui.Yen(r.InitialJpy)} ・ 導入工程 {Ui.Yen(r.ImplementationJpy)}";

        _lines.BeginUpdate();
        _lines.Items.Clear();
        foreach (var l in r.Lines)
        {
            var unit = l.Currency == "JPY" ? $"¥{l.UnitPrice.ToString("#,0.####", CultureInfo.InvariantCulture)}" : $"{l.Currency} {l.UnitPrice.ToString("#,0.######", CultureInfo.InvariantCulture)} (≈¥{l.UnitPriceJpy.ToString("#,0.##", CultureInfo.InvariantCulture)})";
            var item = new ListViewItem([l.Layer, l.Name, l.Cloud, l.QtyText, l.Unit, unit, l.IsQuote ? "要見積" : Ui.Yen(l.MonthlyJpy), l.InitialJpy > 0 ? Ui.Yen(l.InitialJpy) : "", l.QtyRule, l.PriceSource])
            {
                Tag = l,
                ToolTipText = $"{l.Basis}\n{l.Note}\nパターン: {string.Join(", ", l.PatternIds)}",
                UseItemStyleForSubItems = false,
            };
            item.SubItems[9].ForeColor = l.FromDownload ? Ui.Ok : Ui.Muted;
            if (l.IsQuote) item.SubItems[6].ForeColor = Ui.Cond;
            _lines.Items.Add(item);
        }
        _lines.Items.Add(new ListViewItem(["", "合計", "", "", "", "", Ui.Yen(r.MonthlyJpy), Ui.Yen(r.InitialJpy), "", ""]) { Font = Ui.Bold });
        _lines.EndUpdate();

        var sb = new StringBuilder();
        sb.AppendLine($"【{r.Input.Name}】 {r.Input.Cloud} ・ LLM {r.Input.LlmTier} ・ パターン: {string.Join(" / ", r.Patterns.Select(p => $"{p.Name} ({p.Cloud})"))}");
        sb.AppendLine($"計算日時 {r.At.ToLocalTime():yyyy-MM-dd HH:mm} ・ 定義 v{r.DefinitionVersion} ・ 1 USD = {r.FxUsdJpy:0.##} JPY ({r.FxSource})");
        sb.AppendLine();
        sb.AppendLine($"月額 (クラウド・SaaS・回線・運用人員)   {Ui.Yen(r.MonthlyJpy),18}   ({SimulationResult.Man(r.MonthlyJpy)})");
        sb.AppendLine($"年額                                   {Ui.Yen(r.AnnualJpy),18}   ({SimulationResult.Man(r.AnnualJpy)})");
        sb.AppendLine($"初期費用 (機器・一時費用)              {Ui.Yen(r.InitialJpy),18}");
        sb.AppendLine($"導入工程の人件費                       {Ui.Yen(r.ImplementationJpy),18}   ({r.Phases.Sum(p => p.PersonMonths):0.#} 人月 × {Ui.Yen(r.PersonMonthJpy)}、{r.ImplementationMonths:0.#} か月)");
        sb.AppendLine($"初年度合計                             {Ui.Yen(r.FirstYearJpy),18}   ({SimulationResult.Man(r.FirstYearJpy)})");
        sb.AppendLine($"3 年合計                               {Ui.Yen(r.ThreeYearJpy),18}   ({SimulationResult.Man(r.ThreeYearJpy)})");
        sb.AppendLine();
        sb.AppendLine("【効果試算 (前提を明示した試算・断定ではない)】");
        sb.AppendLine($"  削減時間 {r.HoursSavedPerMonth:#,0} 時間/月 (= 利用者 {r.Input.Users:#,0} 人 × {(r.Input.Users == 0 ? 0 : r.HoursSavedPerMonth / r.Input.Users):0.#} 時間) → {Ui.Yen(r.BenefitJpyPerMonth)}/月 (時間あたり {Ui.Yen(r.HourlyCostJpy)})");
        sb.AppendLine($"  月額費用との差 {Ui.Yen(r.BenefitJpyPerMonth - r.MonthlyJpy)}/月 ・ 投資回収 {(r.PaybackMonths is { } pb ? $"{pb:0.#} か月" : "回収できない (前提を見直す)")}");
        sb.AppendLine();
        sb.AppendLine("【単価の出所】 " + (r.Lines.Count(l => l.FromDownload) > 0 ? $"ダウンロードした価格表 {r.Lines.Count(l => l.FromDownload)} 件 / 定義の既定単価 {r.Lines.Count(l => !l.FromDownload)} 件" : "すべて定義の既定単価 (⑦で価格表をダウンロードすると最新値に置き換わる)"));
        if (r.Notes.Count > 0)
        {
            sb.AppendLine().AppendLine("【注意】");
            foreach (var n in r.Notes) sb.AppendLine(" ・ " + n);
        }
        _summary.Text = sb.ToString().Replace("\n", "\r\n");

        _phases.BeginUpdate();
        _phases.Items.Clear();
        foreach (var p in r.Phases)
            _phases.Items.Add(new ListViewItem([p.Name, p.Months.ToString("0.#", CultureInfo.InvariantCulture), p.PersonMonths.ToString("0.#", CultureInfo.InvariantCulture), Ui.Yen(p.CostJpy), string.Join("、", p.Roles), string.Join("、", p.Deliverables)]) { ToolTipText = string.Join("\n", p.Deliverables) });
        _phases.EndUpdate();

        _controls.BeginUpdate();
        _controls.Items.Clear();
        foreach (var c in r.Controls)
        {
            var item = new ListViewItem([c.Level, c.Layer, c.Title, c.Detail]) { Tag = c, ToolTipText = c.Detail, UseItemStyleForSubItems = false };
            item.SubItems[0].BackColor = Ui.LevelBack(c.Level);
            _controls.Items.Add(item);
        }
        _controls.EndUpdate();

        _risks.BeginUpdate();
        _risks.Items.Clear();
        foreach (var k in r.Risks) _risks.Items.Add(new ListViewItem([k.Risk, k.Mitigation]) { ToolTipText = k.Mitigation });
        _risks.EndUpdate();

        var today = DateOnly.FromDateTime(r.At.LocalDateTime);
        _regs.BeginUpdate();
        _regs.Items.Clear();
        foreach (var g in r.RegulationIds.Select(id => d.Regulations.FirstOrDefault(x => x.Id == id)).Where(x => x is not null))
        {
            var nd = g!.NextDate(today);
            _regs.Items.Add(new ListViewItem([g.Name, g.Area, g.Status, nd?.Date ?? "", g.Implication]) { Tag = g, ToolTipText = g.Summary });
        }
        _regs.EndUpdate();

        _cases.BeginUpdate();
        _cases.Items.Clear();
        foreach (var c in r.CaseIds.Select(id => d.Cases.FirstOrDefault(x => x.Id == id)).Where(x => x is not null))
            _cases.Items.Add(new ListViewItem([c!.Company, c.Country, c.UseCase, c.Title, c.Outcome, c.Confidence]) { Tag = c, ToolTipText = c.Summary });
        _cases.EndUpdate();

        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (var x in r.IotDeviceIds.Select(id => d.IotDevices.FirstOrDefault(y => y.Id == id)).Where(x => x is not null))
            _devices.Items.Add(new ListViewItem([x!.Category, x.Name, x.Vendor, x.Measures, string.Join("/", x.Connectivity), x.CloudIntegration, x.Price, x.AvailabilityJapan]) { Tag = x, ToolTipText = x.Notes });
        _devices.EndUpdate();
    }

    private void ShowHop(string? hopId)
    {
        if (_result is null || hopId is null) return;
        var d = _state.Definition;
        var sep = hopId.IndexOf(':');
        var pid = sep > 0 ? hopId[..sep] : "";
        var hid = sep > 0 ? hopId[(sep + 1)..] : hopId;
        var plan = _result.Patterns.FirstOrDefault(p => p.PatternId == pid);
        var hop = plan?.Hops.FirstOrDefault(h => h.Id == hid);
        if (hop is null) return;
        var sb = new StringBuilder();
        sb.AppendLine($"【{hop.Name}】 {hop.Layer} ・ {hop.Zone} ・ {Palette.KindName(hop.Kind)}{(hop.Protocol.Length > 0 ? " ・ 通信: " + hop.Protocol : "")}");
        if (hop.Detail.Length > 0) sb.AppendLine(hop.Detail);
        if (hop.Security.Count > 0) sb.AppendLine("セキュリティ: " + string.Join(" / ", hop.Security));
        sb.AppendLine();
        foreach (var l in _result.Lines.Where(l => hop.ComponentRefs.Contains(l.ComponentId)))
            sb.AppendLine($"  {l.Name}: {l.QtyText} {l.Unit} × {l.Currency} {l.UnitPrice.ToString("#,0.######", CultureInfo.InvariantCulture)} = {Ui.Yen(l.MonthlyJpy)}/月{(l.InitialJpy > 0 ? $" + 初期 {Ui.Yen(l.InitialJpy)}" : "")}  [{l.PriceSource}]");
        foreach (var c in hop.ComponentRefs.Select(d.Component).Where(c => c is not null && _result.Lines.All(l => l.ComponentId != c.Id)))
            sb.AppendLine($"  ({c!.Name}: この入力では数量 0 または条件に合わず費用に入っていない)");
        _hopDetail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private async Task SaveAsync(StoreKind kind)
    {
        if (_result is null)
        {
            Ui.Info(this, "保存", "先に「計算する」。");
            return;
        }
        var store = _state.Store(kind);
        try
        {
            Cursor = Cursors.WaitCursor;
            if (kind == StoreKind.Sql) await store.EnsureReadyAsync();
            var rec = new ScenarioRecord
            {
                Name = _result.Input.Name,
                SavedAt = DateTimeOffset.Now,
                Operator = _state.Operator,
                Cloud = _result.Input.Cloud,
                Patterns = _result.Input.PatternIds,
                MonthlyJpy = _result.MonthlyJpy,
                InitialJpy = _result.InitialJpy + _result.ImplementationJpy,
                FxUsdJpy = _result.FxUsdJpy,
                DefinitionVersion = _result.DefinitionVersion,
                Note = _result.Input.Note,
            };
            await store.SaveScenarioAsync(rec, _result.ToJson(), _result.Rows());
            await store.LogAsync(new OperationRecord { At = rec.SavedAt, Operator = _state.Operator, Machine = Environment.MachineName, Action = "構築例の保存", Detail = $"{rec.Name} 月額 {Ui.Yen(rec.MonthlyJpy)} ({string.Join(",", rec.Patterns)})" });
            _status.Text = $"{StoreNames.Name(kind)} に保存した (鍵 {rec.Key})";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "保存できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task LoadAsync()
    {
        var kind = MessageBox.Show(this, "どちらの保存先から読みますか。\n[はい] ファイル　[いいえ] SQL Server", "保存した構築例", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (kind == DialogResult.Cancel) return;
        var store = _state.Store(kind == DialogResult.Yes ? StoreKind.File : StoreKind.Sql);
        try
        {
            Cursor = Cursors.WaitCursor;
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            var list = await store.ListScenariosAsync(300);
            if (list.Count == 0)
            {
                Ui.Info(this, "保存した構築例", "保存された構築例が無い。");
                return;
            }
            var pick = PickScenario(list);
            if (pick is null) return;
            var json = await store.LoadScenarioJsonAsync(pick);
            if (json is null) return;
            var r = SimulationResult.FromJson(json);
            _state.Scenario = r.Input.Clone();
            LoadFromScenario();
            FillIotCategories();
            LoadFromScenario();
            ShowResult(r, $"{StoreNames.Name(store.Kind)} から読み込み ({pick.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm} 保存)");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private ScenarioRecord? PickScenario(List<ScenarioRecord> list)
    {
        using var f = new Form { Text = "保存した構築例を選ぶ", StartPosition = FormStartPosition.CenterParent, Width = 900, Height = 520, Font = Ui.Base };
        var lv = Ui.List(("保存日時", 130), ("名前", 240), ("クラウド", 70), ("月額", 110), ("初期+導入", 110), ("パターン", 260));
        foreach (var s in list)
            lv.Items.Add(new ListViewItem([s.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), s.Name, s.Cloud, Ui.Yen(s.MonthlyJpy), Ui.Yen(s.InitialJpy), string.Join(",", s.Patterns)]) { Tag = s });
        ScenarioRecord? picked = null;
        var ok = new Button { Text = "開く", DialogResult = DialogResult.OK, Width = 90 };
        lv.DoubleClick += (_, _) => f.DialogResult = DialogResult.OK;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.Add(new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 90 });
        bar.Controls.Add(ok);
        f.Controls.Add(lv);
        f.Controls.Add(bar);
        f.AcceptButton = ok;
        if (f.ShowDialog(this) == DialogResult.OK && lv.SelectedItems.Count == 1) picked = lv.SelectedItems[0].Tag as ScenarioRecord;
        return picked;
    }

    private void ExportHtml()
    {
        if (_result is null) return;
        using var dlg = new SaveFileDialog { Filter = "HTML|*.html", FileName = FileHistoryStore.SafeName(_result.Input.Name) + "_構築例.html" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dlg.FileName, HtmlReport.Write(_result, _state.Definition, _state.Facts, _state.Operator), new UTF8Encoding(false));
        Ui.Open(dlg.FileName);
    }

    private void ExportImage(bool svg)
    {
        if (_canvas.Scene is null) return;
        using var dlg = new SaveFileDialog { Filter = svg ? "SVG|*.svg" : "PNG|*.png", FileName = FileHistoryStore.SafeName(_result?.Input.Name ?? "構成図") + (svg ? ".svg" : ".png") };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (svg) File.WriteAllText(dlg.FileName, SvgWriter.Write(_canvas.Scene), new UTF8Encoding(false));
        else
        {
            using var bmp = GdiRenderer.ToBitmap(_canvas.Scene);
            bmp.Save(dlg.FileName, ImageFormat.Png);
        }
        _status.Text = "保存した: " + dlg.FileName;
    }

    private void CopyImage()
    {
        if (_canvas.Scene is null) return;
        using var bmp = GdiRenderer.ToBitmap(_canvas.Scene);
        Clipboard.SetImage(bmp);
        _status.Text = "図をクリップボードにコピーした (PNG)";
    }

    private void AddCompare()
    {
        if (_result is null) return;
        _compareSet.RemoveAll(r => r.Input.Name == _result.Input.Name);
        _compareSet.Add(_result);
        if (_compareSet.Count > 6) _compareSet.RemoveAt(0);
        FillCompare();
    }

    private void FillCompare()
    {
        _compare.BeginUpdate();
        _compare.Columns.Clear();
        _compare.Items.Clear();
        _compare.Columns.Add("項目", 240);
        foreach (var r in _compareSet) _compare.Columns.Add(r.Input.Name, 200);
        void Row(string label, Func<SimulationResult, string> f) =>
            _compare.Items.Add(new ListViewItem(new[] { label }.Concat(_compareSet.Select(f)).ToArray()));
        if (_compareSet.Count > 0)
        {
            Row("クラウド / LLM", r => $"{r.Input.Cloud} / {r.Input.LlmTier}");
            Row("パターン", r => string.Join(", ", r.Patterns.Select(p => p.Name)));
            Row("AI 利用者 / IoT 台数", r => $"{r.Input.Users:#,0} / {r.Input.TotalIotDevices:#,0}");
            Row("オンプレ接続", r => r.Input.HybridLink);
            Row("月額", r => Ui.Yen(r.MonthlyJpy));
            Row("年額", r => Ui.Yen(r.AnnualJpy));
            Row("初期費用", r => Ui.Yen(r.InitialJpy));
            Row("導入工程", r => $"{Ui.Yen(r.ImplementationJpy)} ({r.ImplementationMonths:0.#} か月)");
            Row("初年度合計", r => Ui.Yen(r.FirstYearJpy));
            Row("3 年合計", r => Ui.Yen(r.ThreeYearJpy));
            Row("効果 (月)", r => Ui.Yen(r.BenefitJpyPerMonth));
            Row("投資回収", r => r.PaybackMonths is { } p ? $"{p:0.#} か月" : "回収できない");
            Row("部品数 / 価格表から", r => $"{r.Lines.Count} / {r.Lines.Count(l => l.FromDownload)}");
            Row("為替", r => $"{r.FxUsdJpy:0.##} ({r.FxSource})");
            Row("必須の対策", r => r.Controls.Count(c => c.Level == "必須").ToString(CultureInfo.InvariantCulture));
        }
        _compare.EndUpdate();
    }
}
