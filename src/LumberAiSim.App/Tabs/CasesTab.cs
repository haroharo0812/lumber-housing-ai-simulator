using System.Text;
using LumberAiSim.Core.Model;

namespace LumberAiSim.App.Tabs;

/// <summary>②事例 (国内・海外): 企業・国・セグメント・用途・IoT で絞り、出典 (一節) と確からしさを確かめる。</summary>
public sealed class CasesTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _region = Ui.Combo(["すべて", "国内", "海外"], 90);
    private readonly ComboBox _segment = Ui.Combo(["(すべて)"], 150);
    private readonly ComboBox _useCase = Ui.Combo(["(すべて)"], 220);
    private readonly CheckBox _iotOnly = new() { Text = "IoT を使う事例だけ", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly CheckBox _confirmedOnly = new() { Text = "確定 (出典本文で確認) だけ", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly TextBox _search = Ui.Text("", 200);
    private readonly ListView _list = Ui.List(("企業", 170), ("国", 70), ("セグメント", 110), ("用途", 150), ("題名", 300), ("年", 60), ("規模", 60), ("IoT", 40), ("クラウド", 70), ("確からしさ", 70), ("出典種別", 110));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly Label _count = Ui.Note("");

    public CasesTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _search.PlaceholderText = "企業名・題名・技術で絞る";
        foreach (var c in new Control[] { _region, _segment, _useCase }) ((ComboBox)c).SelectedIndexChanged += (_, _) => Fill();
        _iotOnly.CheckedChanged += (_, _) => Fill();
        _confirmedOnly.CheckedChanged += (_, _) => Fill();
        _search.TextChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.DoubleClick += (_, _) => OpenSource();

        var bar = Ui.Bar(Ui.Label("地域"), _region, Ui.Label("セグメント"), _segment, Ui.Label("用途"), _useCase, _iotOnly, _confirmedOnly, Ui.Label("検索"), _search,
            Ui.Button("出典を開く", (_, _) => OpenSource()), Ui.Button("選択中のユースケースで絞る", (_, _) => SelectUseCaseFromState()), _count);
        var split = Ui.Split(Orientation.Horizontal, 0.6f);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_detail);
        Controls.Add(split);
        Controls.Add(bar);
        _state.DefinitionChanged += FillFilters;
        FillFilters();
    }

    private void FillFilters()
    {
        var d = _state.Definition;
        _segment.Items.Clear();
        _segment.Items.Add("(すべて)");
        foreach (var s in d.Segments.OrderBy(s => s.Order)) _segment.Items.Add(s.Name);
        _segment.SelectedIndex = 0;
        _useCase.Items.Clear();
        _useCase.Items.Add("(すべて)");
        foreach (var u in d.Cases.Select(c => c.UseCase).Where(u => u.Length > 0).Distinct().OrderBy(u => u, StringComparer.Ordinal)) _useCase.Items.Add(u);
        _useCase.SelectedIndex = 0;
        Fill();
    }

    private void SelectUseCaseFromState()
    {
        var u = _state.UseCase?.UseCase;
        if (u is null) return;
        var i = _useCase.Items.IndexOf(u);
        _useCase.SelectedIndex = i < 0 ? 0 : i;
    }

    private void Fill()
    {
        var d = _state.Definition;
        var seg = _segment.SelectedIndex > 0 ? d.Segments.FirstOrDefault(s => s.Name == (string)_segment.SelectedItem!)?.Id : null;
        var uc = _useCase.SelectedIndex > 0 ? (string)_useCase.SelectedItem! : null;
        var q = _search.Text.Trim();
        var rows = d.Cases.Where(c =>
                (_region.SelectedIndex == 0 || (_region.SelectedIndex == 1) == c.IsDomestic)
                && (seg is null || c.Segment == seg)
                && (uc is null || c.UseCase == uc)
                && (!_iotOnly.Checked || c.Iot)
                && (!_confirmedOnly.Checked || c.Confidence == "確定")
                && (q.Length == 0 || $"{c.Company} {c.Title} {c.Tech} {c.Summary} {c.Vendor}".Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => c.IsDomestic).ThenBy(c => c.Segment, StringComparer.Ordinal).ThenByDescending(c => c.Year, StringComparer.Ordinal).ToList();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var c in rows)
        {
            var item = new ListViewItem([c.Company, c.Country, d.SegmentName(c.Segment), c.UseCase, c.Title, c.Year, c.Scale, c.Iot ? "○" : "", c.Cloud, c.Confidence, c.SourceType])
            {
                Tag = c,
                ToolTipText = Ui.OneLine(c.Summary, 300),
                UseItemStyleForSubItems = false,
            };
            item.SubItems[9].BackColor = c.Confidence == "確定" ? Ui.OkBack : Ui.CondBack;
            if (_state.Facts.NeedsReview(c.FactRef)) item.SubItems[10].ForeColor = Ui.Ng;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        _count.Text = $"{rows.Count} 件 (国内 {rows.Count(c => c.IsDomestic)} / 海外 {rows.Count(c => !c.IsDomestic)} / IoT {rows.Count(c => c.Iot)})";
    }

    private CaseDef? Selected => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as CaseDef : null;

    private void ShowDetail()
    {
        if (Selected is not { } c) return;
        var d = _state.Definition;
        var f = d.Fact(c.FactRef);
        var sb = new StringBuilder();
        sb.AppendLine($"【{c.Company}】 {c.Title}");
        sb.AppendLine($"{c.Country} ・ {d.SegmentName(c.Segment)} ・ {c.UseCase} ・ {c.Year} ・ 規模: {c.Scale} ・ クラウド: {c.Cloud}{(c.Iot ? " ・ IoT あり" : "")}");
        sb.AppendLine().AppendLine(c.Summary);
        sb.AppendLine().AppendLine("【効果 (公表)】 " + c.Outcome);
        if (c.Tech.Length > 0) sb.AppendLine("【技術・製品】 " + c.Tech + (c.Vendor.Length > 0 ? $" (ベンダー: {c.Vendor})" : ""));
        if (c.Lesson.Length > 0) sb.AppendLine("【この企業で参考になる点】 " + c.Lesson);
        sb.AppendLine().AppendLine($"【確からしさ】 {c.Confidence} ・ 出典種別: {c.SourceType}");
        if (f is not null)
        {
            sb.AppendLine($"【出典】 {f.Url}{(f.Date.Length > 0 ? $" ({f.Date})" : "")}{(f.Kind == "pdf" ? " [PDF]" : "")}");
            sb.AppendLine($"  一節: “{f.Anchor}”");
            sb.AppendLine($"  一節の確認: {_state.Facts.StatusText(f.Id)}");
        }
        else sb.AppendLine("【出典】 なし");
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private void OpenSource()
    {
        if (Selected is { } c && _state.Definition.Fact(c.FactRef) is { } f) Ui.Open(f.Url);
    }
}
