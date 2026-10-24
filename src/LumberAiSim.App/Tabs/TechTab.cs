using System.Globalization;
using System.Text;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ③技術・製品・価格: AI 基盤・LLM・文書 AI・建設 DX・IoT 基盤・GPU などを分類とクラウドで絞り、
/// 公表価格 (定義の既定) と、手動ダウンロードした価格表 (Azure 小売価格 API / AWS Price List) の最新値を探せる。
/// </summary>
public sealed class TechTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _category = Ui.Combo(["(すべて)"], 200);
    private readonly ComboBox _cloud = Ui.Combo(["(すべて)"], 110);
    private readonly TextBox _search = Ui.Text("", 200);
    private readonly ListView _list = Ui.List(("名称", 260), ("ベンダー", 120), ("分類", 150), ("クラウド", 70), ("東京", 60), ("データ所在", 110), ("日本語", 60), ("状況", 80), ("課金", 100), ("価格の件数", 70));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly ListView _prices = Ui.List(("項目", 320), ("価格", 100), ("通貨", 50), ("単位", 110), ("リージョン", 110), ("時点", 90), ("出典", 120));
    private readonly ComboBox _priceStore = Ui.Combo(["ファイル", "SQL Server"], 110);
    private readonly TextBox _priceSearch = Ui.Text("", 260);
    private readonly ListView _priceTable = Ui.List(("提供元", 60), ("サービス", 150), ("製品", 200), ("SKU", 160), ("メーター", 300), ("単価", 110), ("通貨", 50), ("単位", 90), ("リージョン", 110), ("発効", 90), ("取得", 90));
    private readonly Label _priceNote = Ui.Note("価格表は⑦でダウンロードする (Azure 小売価格 API・AWS Price List)。ここでは最新値を検索できる。");
    private List<PriceRecord> _latest = [];

    public TechTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _search.PlaceholderText = "名称・ベンダー・メモで絞る";
        _priceSearch.PlaceholderText = "製品・SKU・メーター名の語 (空白区切り、例: GPT 5.4 inp Gl)";
        _category.SelectedIndexChanged += (_, _) => Fill();
        _cloud.SelectedIndexChanged += (_, _) => Fill();
        _search.TextChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => ShowDetail();
        _list.DoubleClick += (_, _) => OpenUrl();
        _prices.DoubleClick += (_, _) =>
        {
            if (_prices.SelectedItems.Count == 1 && _prices.SelectedItems[0].Tag is FactDef f) Ui.Open(f.Url);
        };
        _priceSearch.TextChanged += (_, _) => FillPriceTable();

        var bar = Ui.Bar(Ui.Label("分類"), _category, Ui.Label("クラウド"), _cloud, Ui.Label("検索"), _search,
            Ui.Button("公式ページを開く", (_, _) => OpenUrl()), Ui.Note("価格はダブルクリックで出典を開く"));

        var detailSplit = Ui.Split(Orientation.Vertical, 0.45f);
        detailSplit.Panel1.Controls.Add(_detail);
        detailSplit.Panel2.Controls.Add(_prices);

        var pricePanel = new Panel { Dock = DockStyle.Fill };
        pricePanel.Controls.Add(_priceTable);
        pricePanel.Controls.Add(Ui.Bar(Ui.Label("最新の価格表を検索", bold: true), Ui.Label("保存先"), _priceStore,
            Ui.Button("読み込む", async (_, _) => await LoadPricesAsync()), Ui.Label("語"), _priceSearch, _priceNote));

        var outer = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };
        var p1 = new TabPage("技術・製品 (定義)") { UseVisualStyleBackColor = true };
        var split = Ui.Split(Orientation.Horizontal, 0.55f);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(detailSplit);
        p1.Controls.Add(split);
        p1.Controls.Add(bar);
        var p2 = new TabPage("価格表の検索 (手動ダウンロードした最新値)") { UseVisualStyleBackColor = true };
        p2.Controls.Add(pricePanel);
        outer.TabPages.Add(p1);
        outer.TabPages.Add(p2);
        Controls.Add(outer);
        _state.DefinitionChanged += FillFilters;
        FillFilters();
    }

    private void FillFilters()
    {
        var d = _state.Definition;
        _category.Items.Clear();
        _category.Items.Add("(すべて)");
        foreach (var c in d.Technologies.Select(t => t.Category).Where(c => c.Length > 0).Distinct().OrderBy(c => c, StringComparer.Ordinal)) _category.Items.Add(c);
        _category.SelectedIndex = 0;
        _cloud.Items.Clear();
        _cloud.Items.Add("(すべて)");
        foreach (var c in d.Technologies.Select(t => t.Cloud).Where(c => c.Length > 0).Distinct().OrderBy(c => c, StringComparer.Ordinal)) _cloud.Items.Add(c);
        _cloud.SelectedIndex = 0;
        Fill();
    }

    private void Fill()
    {
        var d = _state.Definition;
        var cat = _category.SelectedIndex > 0 ? (string)_category.SelectedItem! : null;
        var cloud = _cloud.SelectedIndex > 0 ? (string)_cloud.SelectedItem! : null;
        var q = _search.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var t in d.Technologies.Where(t => (cat is null || t.Category == cat) && (cloud is null || t.Cloud == cloud)
                     && (q.Length == 0 || $"{t.Name} {t.Vendor} {t.Notes} {t.Category}".Contains(q, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(t => t.Category, StringComparer.Ordinal).ThenBy(t => t.Cloud, StringComparer.Ordinal).ThenBy(t => t.Name, StringComparer.Ordinal))
        {
            var item = new ListViewItem([t.Name, t.Vendor, t.Category, t.Cloud, t.TokyoRegion, t.DataResidency, t.Japanese, t.Status, t.PricingModel, t.Prices.Count.ToString(CultureInfo.InvariantCulture)])
            {
                Tag = t,
                ToolTipText = Ui.OneLine(t.Notes, 300),
                UseItemStyleForSubItems = false,
            };
            if (t.Status.Contains("終了", StringComparison.Ordinal)) item.SubItems[7].ForeColor = Ui.Ng;
            if (t.TokyoRegion == "不可") item.SubItems[4].ForeColor = Ui.Ng;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
    }

    private TechnologyDef? Selected => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as TechnologyDef : null;

    private void ShowDetail()
    {
        if (Selected is not { } t) return;
        var d = _state.Definition;
        var sb = new StringBuilder();
        sb.AppendLine($"【{t.Name}】 {t.Vendor} ・ {t.Category} ・ {t.Cloud}");
        sb.AppendLine($"東京/日本リージョン: {t.TokyoRegion} ・ データ所在: {t.DataResidency} ・ 日本語: {t.Japanese} ・ 状況: {t.Status} ・ 課金: {t.PricingModel}");
        if (t.UseCases.Count > 0) sb.AppendLine("用途: " + string.Join("、", t.UseCases));
        if (t.Notes.Length > 0) sb.AppendLine().AppendLine(t.Notes);
        if (t.Url.Length > 0) sb.AppendLine().AppendLine("公式: " + t.Url);
        foreach (var f in t.FactRefs.Select(d.Fact).Where(f => f is not null))
            sb.AppendLine($"出典 [{f!.Id}] {f.Ja} — {f.Url} ({_state.Facts.StatusText(f.Id)})");
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
        _prices.BeginUpdate();
        _prices.Items.Clear();
        foreach (var p in t.Prices)
        {
            var f = d.Fact(p.FactRef);
            _prices.Items.Add(new ListViewItem([p.Item, p.Value.ToString("#,0.######", CultureInfo.InvariantCulture), p.Currency, p.Unit, p.Region, p.AsOf, f is null ? "" : _state.Facts.StatusText(f.Id)]) { Tag = f, ToolTipText = f?.Ja ?? "" });
        }
        _prices.EndUpdate();
    }

    private void OpenUrl()
    {
        if (Selected is { } t && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(t.Url);
    }

    private async Task LoadPricesAsync()
    {
        var store = _state.Store(_priceStore.SelectedIndex == 1 ? StoreKind.Sql : StoreKind.File);
        try
        {
            Cursor = Cursors.WaitCursor;
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            _latest = await store.LatestPricesAsync();
            _priceNote.Text = $"{StoreNames.Name(store.Kind)}: 最新単価 {_latest.Count:#,0} 件 (Azure {_latest.Count(p => p.Provider == "azure"):#,0} / AWS {_latest.Count(p => p.Provider == "aws"):#,0})";
            FillPriceTable();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "価格表を読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void FillPriceTable()
    {
        var terms = _priceSearch.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rows = _latest.Where(p => terms.All(t => $"{p.Service} {p.Product} {p.Sku} {p.Meter}".Contains(t, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Provider, StringComparer.Ordinal).ThenBy(p => p.Service, StringComparer.Ordinal).ThenBy(p => p.Product, StringComparer.Ordinal).ThenBy(p => p.Meter, StringComparer.Ordinal).Take(500);
        _priceTable.BeginUpdate();
        _priceTable.Items.Clear();
        foreach (var p in rows)
        {
            var item = new ListViewItem([p.Provider, p.Service, p.Product, p.Sku, p.Meter, p.Price.ToString("#,0.########", CultureInfo.InvariantCulture), p.Currency, p.Unit, p.Region, p.EffectiveDate, p.FetchedAt.ToLocalTime().ToString("yyyy-MM-dd")])
            {
                Tag = p,
                UseItemStyleForSubItems = false,
            };
            if (p.IsChanged) item.SubItems[5].BackColor = Ui.CondBack;
            if (p.IsNew) item.SubItems[4].BackColor = Ui.InfoBack;
            _priceTable.Items.Add(item);
        }
        _priceTable.EndUpdate();
    }
}
