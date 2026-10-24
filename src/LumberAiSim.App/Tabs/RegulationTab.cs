using System.Globalization;
using System.Text;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ⑤規制・制度・統計: AI / 個人情報 / 建築 / 木材 / 電波 / 労働安全などの法令・ガイドラインを期日順に並べ、
/// 設計・運用への含意を見せる。業界統計 (住宅着工・木材自給率・就業者など) と、手動ダウンロードした為替の最新値も出す。
/// </summary>
public sealed class RegulationTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _area = Ui.Combo(["(すべて)"], 150);
    private readonly ComboBox _jurisdiction = Ui.Combo(["(すべて)"], 100);
    private readonly CheckBox _upcoming = new() { Text = "今日以降に期日があるものだけ", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly ListView _list = Ui.List(("名称", 360), ("法域", 60), ("区分", 100), ("状況", 110), ("次の期日", 100), ("次の出来事", 240), ("関係する用途", 260));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly ListView _stats = Ui.List(("統計・数値", 300), ("値", 130), ("単位", 70), ("期間", 110), ("出典", 240), ("傾向", 150), ("含意", 400));
    private readonly Label _fxNote = Ui.Note("");

    public RegulationTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _area.SelectedIndexChanged += (_, _) => Fill();
        _jurisdiction.SelectedIndexChanged += (_, _) => Fill();
        _upcoming.CheckedChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.DoubleClick += (_, _) => OpenUrl();
        _stats.DoubleClick += (_, _) =>
        {
            if (_stats.SelectedItems.Count == 1 && _stats.SelectedItems[0].Tag is FactDef f) Ui.Open(f.Url);
        };

        var bar = Ui.Bar(Ui.Label("区分"), _area, Ui.Label("法域"), _jurisdiction, _upcoming, Ui.Button("公式ページを開く", (_, _) => OpenUrl()));
        var regSplit = Ui.Split(Orientation.Horizontal, 0.6f);
        regSplit.Panel1.Controls.Add(_list);
        regSplit.Panel2.Controls.Add(_detail);
        var p1 = new TabPage("規制・制度・標準 (期日順)") { UseVisualStyleBackColor = true };
        p1.Controls.Add(regSplit);
        p1.Controls.Add(bar);

        var statPanel = new Panel { Dock = DockStyle.Fill };
        statPanel.Controls.Add(_stats);
        statPanel.Controls.Add(Ui.Bar(Ui.Label("業界統計・市場の数値 (ダブルクリックで出典)", bold: true),
            Ui.Button("為替の最新値を読む (ファイル)", async (_, _) => await LoadFxAsync(StoreKind.File)),
            Ui.Button("為替の最新値を読む (SQL Server)", async (_, _) => await LoadFxAsync(StoreKind.Sql)), _fxNote));
        var p2 = new TabPage("業界統計・市場") { UseVisualStyleBackColor = true };
        p2.Controls.Add(statPanel);

        var outer = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };
        outer.TabPages.Add(p1);
        outer.TabPages.Add(p2);
        Controls.Add(outer);
        _state.DefinitionChanged += FillFilters;
        FillFilters();
    }

    private void FillFilters()
    {
        var d = _state.Definition;
        void Refill(ComboBox cb, IEnumerable<string> values)
        {
            cb.Items.Clear();
            cb.Items.Add("(すべて)");
            foreach (var v in values.Where(v => v.Length > 0).Distinct().OrderBy(v => v, StringComparer.Ordinal)) cb.Items.Add(v);
            cb.SelectedIndex = 0;
        }
        Refill(_area, d.Regulations.Select(r => r.Area));
        Refill(_jurisdiction, d.Regulations.Select(r => r.Jurisdiction));
        Fill();
        FillStats();
    }

    private void Fill()
    {
        var d = _state.Definition;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var area = _area.SelectedIndex > 0 ? (string)_area.SelectedItem! : null;
        var jur = _jurisdiction.SelectedIndex > 0 ? (string)_jurisdiction.SelectedItem! : null;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var r in d.Regulations.Where(r => (area is null || r.Area == area) && (jur is null || r.Jurisdiction == jur) && (!_upcoming.Checked || r.NextDate(today) is not null))
                     .OrderBy(r => r.NextDate(today)?.Date ?? "9999", StringComparer.Ordinal).ThenBy(r => r.Area, StringComparer.Ordinal))
        {
            var nd = r.NextDate(today);
            var item = new ListViewItem([r.Name, r.Jurisdiction, r.Area, r.Status, nd?.Date ?? "", nd?.Event ?? "", string.Join("、", r.AppliesTo)])
            {
                Tag = r,
                ToolTipText = Ui.OneLine(r.Summary, 300),
                UseItemStyleForSubItems = false,
            };
            if (nd is not null && DateOnly.TryParse(nd.Date, out var dd) && dd <= today.AddMonths(12)) item.SubItems[4].BackColor = Ui.CondBack;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
    }

    private RegulationDef? Selected => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as RegulationDef : null;

    private void ShowDetail()
    {
        if (Selected is not { } r) return;
        var d = _state.Definition;
        var sb = new StringBuilder();
        sb.AppendLine($"【{r.Name}】 {r.Jurisdiction} ・ {r.Area} ・ {r.Status}");
        sb.AppendLine().AppendLine(r.Summary);
        sb.AppendLine().AppendLine("【AI/IoT システムへの含意】 " + r.Implication);
        if (r.KeyDates.Count > 0)
        {
            sb.AppendLine().AppendLine("【期日】");
            foreach (var k in r.KeyDates.OrderBy(k => k.Date, StringComparer.Ordinal)) sb.AppendLine($" ・ {k.Date}  {k.Event}");
        }
        if (r.AppliesTo.Count > 0) sb.AppendLine().AppendLine("【関係する用途】 " + string.Join("、", r.AppliesTo));
        if (r.Url.Length > 0) sb.AppendLine().AppendLine("公式: " + r.Url);
        foreach (var f in r.FactRefs.Select(d.Fact).Where(f => f is not null))
            sb.AppendLine($"出典 [{f!.Id}] {f.Ja} — {f.Url}{(f.Kind == "pdf" ? " [PDF]" : "")} ({_state.Facts.StatusText(f.Id)})\n  一節 “{f.Anchor}”");
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private void OpenUrl()
    {
        if (Selected is { } r && r.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(r.Url);
    }

    private void FillStats()
    {
        var d = _state.Definition;
        _stats.BeginUpdate();
        _stats.Items.Clear();
        foreach (var s in d.Stats)
        {
            var f = d.Fact(s.FactRef);
            _stats.Items.Add(new ListViewItem([s.Name, s.Value is { } v ? v.ToString("#,0.####", CultureInfo.InvariantCulture) : "", s.Unit, s.Period, s.Source, s.Trend, s.Implication]) { Tag = f, ToolTipText = f?.Ja ?? "" });
        }
        _stats.EndUpdate();
    }

    private async Task LoadFxAsync(StoreKind kind)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.Store(kind);
            if (kind == StoreKind.Sql) await store.EnsureReadyAsync();
            var stats = await store.ListStatsAsync(null, 50);
            if (stats.Count == 0)
            {
                _fxNote.Text = $"{StoreNames.Name(kind)} に為替の取得記録が無い (⑦で「為替」をダウンロードする)";
                return;
            }
            _fxNote.Text = string.Join(" ・ ", stats.GroupBy(s => s.Series).Select(g => g.OrderByDescending(s => s.FetchedAt).First()).Select(s => $"{s.Series} = {s.Value} ({s.Period}、取得 {s.FetchedAt.ToLocalTime():MM/dd HH:mm})"));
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
}
