using System.Text;
using LumberAiSim.Core.Model;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ①業界と AI ユースケース: バリューチェーンの 7 セグメントごとに AI ユースケースを並べ、
/// 課題・AI 技術・必要なデータ・KPI (出典付き)・落とし穴・関係する事例とパターンを見せる。
/// 「この用途で構築例を作る」で⑥へパターンを渡す。
/// </summary>
public sealed class OverviewTab : UserControl
{
    private readonly AppState _state;
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, Font = Ui.Base, HideSelection = false, FullRowSelect = true, ShowLines = true };
    private readonly Label _header = new() { Dock = DockStyle.Top, Font = Ui.Big, AutoSize = false, Height = 34, Padding = new Padding(8, 6, 8, 0), ForeColor = Ui.Brand };
    private readonly Label _tags = new() { Dock = DockStyle.Top, Font = Ui.Base, AutoSize = false, Height = 24, Padding = new Padding(8, 2, 8, 0), ForeColor = Ui.Muted };
    private readonly TextBox _summary = Ui.ReadOnlyText();
    private readonly ListView _kpis = Ui.List(("指標", 220), ("目安の効果 (公開情報)", 360), ("出典", 120));
    private readonly ListView _cases = Ui.List(("企業", 160), ("国", 60), ("年", 60), ("題名", 320), ("効果 (公表)", 260), ("確からしさ", 70));
    private readonly ListView _patterns = Ui.List(("参照パターン", 300), ("クラウド", 160), ("IoT", 50), ("概要", 400));
    private bool _busy;

    public OverviewTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _tree.AfterSelect += (_, _) =>
        {
            if (!_busy && _tree.SelectedNode?.Tag is UseCaseDef u) _state.SelectUseCase(u.Id);
        };
        _cases.DoubleClick += (_, _) =>
        {
            if (_cases.SelectedItems.Count == 1 && _cases.SelectedItems[0].Tag is CaseDef c && _state.Definition.Fact(c.FactRef) is { } f) Ui.Open(f.Url);
        };
        _kpis.DoubleClick += (_, _) =>
        {
            if (_kpis.SelectedItems.Count == 1 && _kpis.SelectedItems[0].Tag is FactDef f) Ui.Open(f.Url);
        };

        var buttons = Ui.Bar(
            Ui.Button("この用途で構築例を作る (⑥へ)", (_, _) =>
            {
                if (_state.UseCase is not { } u) return;
                if (u.PatternRefs.Count == 0)
                {
                    Ui.Info(this, "構築例", "このユースケースに対応する参照パターンが定義に無い。⑥で近いパターンを選ぶ。");
                    _state.Navigate(MainForm.TabSimulation);
                    return;
                }
                _state.AddPatternsToScenario(u.PatternRefs);
                _state.Navigate(MainForm.TabSimulation);
            }),
            Ui.Button("この用途の事例を見る (②へ)", (_, _) => _state.Navigate(MainForm.TabCases)),
            Ui.Button("技術・製品を見る (③へ)", (_, _) => _state.Navigate(MainForm.TabTech)),
            Ui.Note("KPI・事例はダブルクリックで出典を開く"));

        var lists = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };
        lists.TabPages.Add(Page("KPI の目安 (出典付き)", _kpis));
        lists.TabPages.Add(Page("関係する事例", _cases));
        lists.TabPages.Add(Page("参照パターン (構築例の型)", _patterns));

        var right = Ui.Split(Orientation.Horizontal, 0.42f);
        var rightTop = new Panel { Dock = DockStyle.Fill };
        rightTop.Controls.Add(_summary);
        rightTop.Controls.Add(buttons);
        rightTop.Controls.Add(_tags);
        rightTop.Controls.Add(_header);
        right.Panel1.Controls.Add(rightTop);
        right.Panel2.Controls.Add(lists);

        var split = Ui.Split(Orientation.Vertical, 0.27f);
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_tree);
        left.Controls.Add(Ui.Bar(Ui.Label("バリューチェーン → AI ユースケース", bold: true)));
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(right);
        Controls.Add(split);

        _state.DefinitionChanged += Fill;
        _state.SelectionChanged += ShowSelected;
        Fill();
    }

    private static TabPage Page(string title, Control c)
    {
        var p = new TabPage(title) { UseVisualStyleBackColor = true };
        p.Controls.Add(c);
        return p;
    }

    private void Fill()
    {
        _busy = true;
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        var d = _state.Definition;
        foreach (var seg in d.Segments.OrderBy(s => s.Order))
        {
            var ucs = d.UseCases.Where(u => u.Segment == seg.Id).ToList();
            var node = new TreeNode($"{seg.Name} ({ucs.Count})") { Tag = seg, NodeFont = Ui.Bold, ToolTipText = seg.Description };
            foreach (var u in ucs) node.Nodes.Add(new TreeNode($"{u.Name}{(u.Iot ? " [IoT]" : "")}") { Tag = u, ToolTipText = u.Summary });
            _tree.Nodes.Add(node);
        }
        _tree.ExpandAll();
        _tree.EndUpdate();
        _busy = false;
        ShowSelected();
    }

    private void ShowSelected()
    {
        var u = _state.UseCase;
        if (u is null)
        {
            _header.Text = "ユースケースを選ぶ";
            return;
        }
        _busy = true;
        foreach (TreeNode seg in _tree.Nodes)
            foreach (TreeNode n in seg.Nodes)
                if (n.Tag is UseCaseDef x && x.Id == u.Id) _tree.SelectedNode = n;
        _busy = false;
        var d = _state.Definition;
        _header.Text = u.Name;
        _tags.Text = $"{d.SegmentName(u.Segment)} ・ 区分: {u.UseCase} ・ 成熟度: {u.Maturity}{(u.Iot ? " ・ IoT: " + string.Join("、", u.IotDeviceCategories) : "")}";
        var sb = new StringBuilder();
        sb.AppendLine(u.Summary);
        if (u.Problem.Length > 0) sb.AppendLine().AppendLine("【現場の課題】 " + u.Problem);
        if (u.AiTech.Count > 0) sb.AppendLine("【AI 技術】 " + string.Join("、", u.AiTech));
        if (u.DataNeeds.Count > 0) sb.AppendLine("【必要なデータ】 " + string.Join("、", u.DataNeeds));
        if (u.Pitfalls.Count > 0)
        {
            sb.AppendLine().AppendLine("【落とし穴】");
            foreach (var p in u.Pitfalls) sb.AppendLine(" ・ " + p);
        }
        if (u.Sizing.Count > 0)
        {
            sb.AppendLine().AppendLine("【費用計算の前提値】");
            foreach (var s in u.Sizing) sb.AppendLine($" ・ {s.Key} = {s.Value:#,0.##} {s.Note}{(s.FactRef is null ? "" : $" [{s.FactRef}]")}");
        }
        var regs = d.Regulations.Where(r => r.AppliesTo.Contains(u.UseCase)).ToList();
        if (regs.Count > 0) sb.AppendLine().AppendLine("【関係する規制・制度】 " + string.Join(" / ", regs.Select(r => r.Name)));
        _summary.Text = sb.ToString().Replace("\n", "\r\n");

        _kpis.BeginUpdate();
        _kpis.Items.Clear();
        foreach (var k in u.Kpis)
        {
            var f = d.Fact(k.FactRef);
            _kpis.Items.Add(new ListViewItem([k.Name, k.TypicalEffect, f is null ? "" : _state.Facts.StatusText(f.Id)]) { Tag = f, ToolTipText = f?.Ja ?? "" });
        }
        _kpis.EndUpdate();
        Ui.AutoWidth(_kpis, 100);

        _cases.BeginUpdate();
        _cases.Items.Clear();
        foreach (var c in d.Cases.Where(c => c.UseCase == u.UseCase).OrderByDescending(c => c.IsDomestic).ThenByDescending(c => c.Year, StringComparer.Ordinal))
        {
            var item = new ListViewItem([c.Company, c.Country, c.Year, c.Title, c.Outcome, c.Confidence]) { Tag = c, ToolTipText = c.Summary, UseItemStyleForSubItems = false };
            if (c.Confidence == "推論") item.SubItems[5].ForeColor = Ui.Cond;
            _cases.Items.Add(item);
        }
        _cases.EndUpdate();

        _patterns.BeginUpdate();
        _patterns.Items.Clear();
        foreach (var p in u.PatternRefs.Select(d.Pattern).Where(p => p is not null))
            _patterns.Items.Add(new ListViewItem([p!.Name, string.Join(" / ", p.Variants.Select(v => v.Cloud)), p.Iot ? "○" : "", p.Summary]) { Tag = p, ToolTipText = p.Summary });
        _patterns.EndUpdate();
        Ui.AutoWidth(_patterns, 200);
    }
}
