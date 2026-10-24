using System.Diagnostics;
using LumberAiSim.App.Tabs;

namespace LumberAiSim.App;

/// <summary>
/// メイン画面。タブの中身は初めて開いたときに作る (起動を軽くするため)。
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppState _state;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.Base, Padding = new Point(10, 4) };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _startup = new();
    private readonly Dictionary<TabPage, Func<Control>> _factories = [];
    private readonly Stopwatch _since;

    public const int TabOverview = 0, TabCases = 1, TabTech = 2, TabIot = 3, TabRegulation = 4, TabSimulation = 5, TabUpdate = 6, TabHistory = 7, TabDefinition = 8, TabSettings = 9;

    public MainForm(AppState state, Stopwatch since)
    {
        _state = state;
        _since = since;
        Text = "木材建材・住宅 AI 構築シミュレーター — 世界の AI/IoT 活用情報の手動収集と、現実的な構築例の試算";
        Font = Ui.Base;
        Width = 1440;
        Height = 920;
        MinimumSize = new Size(1024, 660);
        StartPosition = FormStartPosition.CenterScreen;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (ArgumentException)
        {
        }

        Add("① 業界と AI ユースケース", () => new OverviewTab(_state));
        Add("② 事例 (国内・海外)", () => new CasesTab(_state));
        Add("③ 技術・製品・価格", () => new TechTab(_state));
        Add("④ IoT 機器", () => new IotTab(_state));
        Add("⑤ 規制・制度・統計", () => new RegulationTab(_state));
        Add("⑥ 構築例シミュレーション", () => new SimulationTab(_state));
        Add("⑦ 情報の手動更新", () => new UpdateTab(_state));
        Add("⑧ 履歴", () =>
        {
            var t = new HistoryTab(_state);
            _ = t.LoadFileHistoryOnceAsync();
            return t;
        });
        Add("⑨ 定義", () => new DefinitionTab(_state));
        Add("⑩ 設定", () => new SettingsTab(_state));
        _tabs.SelectedIndexChanged += (_, _) => Ensure(_tabs.SelectedTab);

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 4, 6, 2), BackColor = Color.FromArgb(240, 244, 248) };
        top.Controls.Add(new Label { Text = "木材建材・住宅 AI 構築シミュレーター", Font = Ui.Title, AutoSize = true, Margin = new Padding(3, 6, 18, 3), ForeColor = Ui.Brand });
        top.Controls.Add(Ui.Note("情報の取得・定義の更新はすべて手動 (自動では動かない)。SQL Server は使う操作のときだけ接続する。費用・効果は公表価格と入力した規模からの試算で、見積や断定ではない。"));

        var strip = new StatusStrip();
        strip.Items.AddRange([_status, _startup]);
        Controls.Add(_tabs);
        Controls.Add(top);
        Controls.Add(strip);

        _state.DefinitionChanged += UpdateStatus;
        _state.FactsChanged += UpdateStatus;
        _state.NavigateRequested += i =>
        {
            if (i >= 0 && i < _tabs.TabPages.Count)
            {
                _tabs.SelectedIndex = i;
                Ensure(_tabs.SelectedTab);
            }
        };
        UpdateStatus();
        Ensure(_tabs.TabPages[0]);
        Shown += (_, _) =>
        {
            _startup.Text = $"起動 {_since.Elapsed.TotalSeconds:0.00} 秒";
            if (_state.Definitions.LoadWarning is { } w) Ui.Info(this, "定義", w);
        };
    }

    private void Add(string title, Func<Control> factory)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        _tabs.TabPages.Add(page);
        _factories[page] = factory;
    }

    /// <summary>そのタブを初めて開いたときだけ中身を作る。</summary>
    public void Ensure(TabPage? page)
    {
        if (page is null || !_factories.Remove(page, out var f)) return;
        Cursor = Cursors.WaitCursor;
        page.SuspendLayout();
        page.Controls.Add(f());
        page.ResumeLayout();
        Cursor = Cursors.Default;
    }

    public TabControl Tabs => _tabs;

    private void UpdateStatus()
    {
        var d = _state.Definition;
        var review = d.Facts.Count(f => _state.Facts.NeedsReview(f.Id));
        _status.Text = $"定義 v{d.Version} (出典確認 {d.CapturedAt}) ・ ユースケース {d.UseCases.Count} ・ 事例 {d.Cases.Count} (国内 {d.Cases.Count(c => c.IsDomestic)}) ・ 技術 {d.Technologies.Count} ・ IoT 機器 {d.IotDevices.Count} ・ 規制 {d.Regulations.Count} ・ 部品 {d.Components.Count} ・ パターン {d.Patterns.Count} ・ 出典 {d.Facts.Count}{(review > 0 ? $" (要確認 {review})" : "")} ・ データ: {_state.DataRoot}";
    }
}
