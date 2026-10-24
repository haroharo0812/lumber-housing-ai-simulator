using System.Text;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ④IoT 機器: 事前調査で集めた具体的な製品名 (定義) と、手動ダウンロード (総務省 技適 Web-API・機器カタログ・メーカーページの抽出) や
/// 手動登録で蓄えた機器名 (ファイル / SQL Server) を並べる。機器カテゴリを構築例の IoT 台数へ渡せる。
/// </summary>
public sealed class IotTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _category = Ui.Combo(["(すべて)"], 190);
    private readonly ComboBox _segment = Ui.Combo(["(すべて)"], 150);
    private readonly ComboBox _conn = Ui.Combo(["(すべて)"], 120);
    private readonly TextBox _search = Ui.Text("", 180);
    private readonly ListView _catalog = Ui.List(("カテゴリ", 150), ("製品名", 200), ("メーカー", 140), ("国", 60), ("測るもの・用途", 220), ("通信", 130), ("電源", 70), ("クラウド連携", 200), ("価格", 110), ("国内入手", 90), ("技適", 50));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly ComboBox _store = Ui.Combo(["ファイル", "SQL Server"], 110);
    private readonly ComboBox _sourceKind = Ui.Combo(["(すべて)", "技適 Web-API", "機器カタログ", "ページ抽出", "手動登録"], 130);
    private readonly TextBox _collectedSearch = Ui.Text("", 200);
    private readonly ListView _collected = Ui.List(("登録日時", 120), ("出所", 100), ("機器名 (型式)", 240), ("事業者", 200), ("カテゴリ", 120), ("無線設備の種別", 220), ("番号", 120), ("年月日", 90), ("情報源", 240));
    private readonly Label _collectedNote = Ui.Note("機器名の収集は⑦「情報の手動更新」の『IoT 機器名』グループで行う (総務省 技適 Web-API 等)。");
    private List<DeviceRecord> _devices = [];

    public IotTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _search.PlaceholderText = "製品名・メーカー・用途で絞る";
        _collectedSearch.PlaceholderText = "機器名・事業者で絞る";
        foreach (var cb in new[] { _category, _segment, _conn }) cb.SelectedIndexChanged += (_, _) => FillCatalog();
        _search.TextChanged += (_, _) => FillCatalog();
        _catalog.SelectedIndexChanged += (_, _) => ShowDetail();
        _catalog.DoubleClick += (_, _) => OpenUrl();
        _sourceKind.SelectedIndexChanged += (_, _) => FillCollected();
        _collectedSearch.TextChanged += (_, _) => FillCollected();
        _collected.DoubleClick += (_, _) =>
        {
            if (_collected.SelectedItems.Count == 1 && _collected.SelectedItems[0].Tag is DeviceRecord d && d.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(d.Url);
        };

        var bar = Ui.Bar(Ui.Label("カテゴリ"), _category, Ui.Label("セグメント"), _segment, Ui.Label("通信"), _conn, Ui.Label("検索"), _search,
            Ui.Button("公式ページを開く", (_, _) => OpenUrl()),
            Ui.Button("このカテゴリを構築例の IoT 台数へ (⑥)", (_, _) => AddToScenario()));

        var catalogSplit = Ui.Split(Orientation.Horizontal, 0.62f);
        catalogSplit.Panel1.Controls.Add(_catalog);
        catalogSplit.Panel2.Controls.Add(_detail);
        var p1 = new TabPage("機器カタログ (定義・事前調査の製品名)") { UseVisualStyleBackColor = true };
        p1.Controls.Add(catalogSplit);
        p1.Controls.Add(bar);

        var collectedPanel = new Panel { Dock = DockStyle.Fill };
        collectedPanel.Controls.Add(_collected);
        collectedPanel.Controls.Add(Ui.Bar(Ui.Label("保存先"), _store, Ui.Button("読み込む", async (_, _) => await LoadCollectedAsync()),
            Ui.Label("出所"), _sourceKind, Ui.Label("検索"), _collectedSearch,
            Ui.Button("機器を手動で登録", async (_, _) => await RegisterAsync()),
            Ui.Button("機器名の収集へ (⑦)", (_, _) => _state.Navigate(MainForm.TabUpdate)), _collectedNote));
        var p2 = new TabPage("収集した機器名 (技適 Web-API・カタログ・ページ抽出・手動登録)") { UseVisualStyleBackColor = true };
        p2.Controls.Add(collectedPanel);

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
        Refill(_category, d.IotDevices.Select(x => x.Category));
        _segment.Items.Clear();
        _segment.Items.Add("(すべて)");
        foreach (var s in d.Segments.OrderBy(s => s.Order)) _segment.Items.Add(s.Name);
        _segment.SelectedIndex = 0;
        Refill(_conn, d.IotDevices.SelectMany(x => x.Connectivity));
        FillCatalog();
    }

    private void FillCatalog()
    {
        var d = _state.Definition;
        var cat = _category.SelectedIndex > 0 ? (string)_category.SelectedItem! : null;
        var seg = _segment.SelectedIndex > 0 ? d.Segments.FirstOrDefault(s => s.Name == (string)_segment.SelectedItem!)?.Id : null;
        var conn = _conn.SelectedIndex > 0 ? (string)_conn.SelectedItem! : null;
        var q = _search.Text.Trim();
        _catalog.BeginUpdate();
        _catalog.Items.Clear();
        foreach (var x in d.IotDevices.Where(x => (cat is null || x.Category == cat) && (seg is null || x.Segment == seg) && (conn is null || x.Connectivity.Contains(conn))
                     && (q.Length == 0 || $"{x.Name} {x.Vendor} {x.Measures} {x.Notes}".Contains(q, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.Vendor, StringComparer.Ordinal))
        {
            var item = new ListViewItem([x.Category, x.Name, x.Vendor, x.Country, x.Measures, string.Join("/", x.Connectivity), x.Power, x.CloudIntegration, x.Price, x.AvailabilityJapan, x.Giteki])
            {
                Tag = x,
                ToolTipText = Ui.OneLine(x.Notes, 300),
                UseItemStyleForSubItems = false,
            };
            if (x.AvailabilityJapan.Contains("国内", StringComparison.Ordinal)) item.SubItems[9].BackColor = Ui.OkBack;
            _catalog.Items.Add(item);
        }
        _catalog.EndUpdate();
    }

    private IotDeviceDef? Selected => _catalog.SelectedItems.Count == 1 ? _catalog.SelectedItems[0].Tag as IotDeviceDef : null;

    private void ShowDetail()
    {
        if (Selected is not { } x) return;
        var d = _state.Definition;
        var sb = new StringBuilder();
        sb.AppendLine($"【{x.Vendor} {x.Name}】 {x.Category} ・ {x.Country} ・ {d.SegmentName(x.Segment)}");
        sb.AppendLine($"測るもの・用途: {x.Measures}");
        sb.AppendLine($"通信: {string.Join(" / ", x.Connectivity)} ・ 電源: {x.Power}");
        sb.AppendLine($"クラウド連携: {x.CloudIntegration}");
        if (x.Api.Length > 0) sb.AppendLine($"API・連携手段: {x.Api}");
        sb.AppendLine($"価格: {x.Price} ・ 国内入手: {x.AvailabilityJapan} ・ 技適: {x.Giteki}");
        if (x.UseCases.Count > 0) sb.AppendLine("用途区分: " + string.Join("、", x.UseCases));
        if (x.Notes.Length > 0) sb.AppendLine().AppendLine(x.Notes);
        if (x.Url.Length > 0) sb.AppendLine().AppendLine("公式: " + x.Url);
        if (d.Fact(x.FactRef) is { } f) sb.AppendLine($"出典 [{f.Id}] {f.Ja} — 一節 “{f.Anchor}” ({_state.Facts.StatusText(f.Id)})");
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private void OpenUrl()
    {
        if (Selected is { } x && x.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(x.Url);
    }

    private void AddToScenario()
    {
        var cat = Selected?.Category ?? (_category.SelectedIndex > 0 ? (string)_category.SelectedItem! : null);
        if (cat is null)
        {
            Ui.Info(this, "IoT 台数", "機器 (またはカテゴリ) を選ぶ。");
            return;
        }
        var cur = _state.Scenario.IotDeviceCount(cat);
        var s = Prompt.Show(this, "構築例の IoT 台数", $"「{cat}」の台数 (構築例の入力に入れる)", cur > 0 ? cur.ToString() : "100");
        if (s is null || !int.TryParse(s, out var n) || n < 0) return;
        _state.Scenario.IotDevices[cat] = n;
        _state.NotifyScenarioChanged();
        _state.Navigate(MainForm.TabSimulation);
    }

    private async Task LoadCollectedAsync()
    {
        var store = _state.Store(_store.SelectedIndex == 1 ? StoreKind.Sql : StoreKind.File);
        try
        {
            Cursor = Cursors.WaitCursor;
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            _devices = await store.ListDevicesAsync(20000);
            _collectedNote.Text = $"{StoreNames.Name(store.Kind)}: 機器名 {_devices.Count:#,0} 件 (事業者 {_devices.Select(x => x.Vendor).Distinct(StringComparer.OrdinalIgnoreCase).Count():#,0})";
            FillCollected();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "機器名を読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void FillCollected()
    {
        var kind = _sourceKind.SelectedIndex > 0 ? (string)_sourceKind.SelectedItem! : null;
        var q = _collectedSearch.Text.Trim();
        _collected.BeginUpdate();
        _collected.Items.Clear();
        foreach (var x in _devices.Where(x => (kind is null || x.Source == kind) && (q.Length == 0 || $"{x.Name} {x.Vendor} {x.Model} {x.Radio}".Contains(q, StringComparison.OrdinalIgnoreCase))).Take(5000))
        {
            var item = new ListViewItem([x.RegisteredAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), x.Source, x.Name, x.Vendor, x.Category, x.Radio, x.CertNo, x.CertDate, x.SourceName])
            {
                Tag = x,
                ToolTipText = x.Note,
                UseItemStyleForSubItems = false,
            };
            if (x.IsNew) item.SubItems[2].BackColor = Ui.CondBack;
            _collected.Items.Add(item);
        }
        _collected.EndUpdate();
    }

    private async Task RegisterAsync()
    {
        var cats = _state.Definition.IotDevices.Select(x => x.Category).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var v = FormDialog.Show(this, "機器を手動で登録", [
            ("name", "機器名 (型式)", "", null),
            ("vendor", "メーカー・事業者", "", null),
            ("category", "カテゴリ", cats.FirstOrDefault() ?? "", cats),
            ("connectivity", "通信", "", ["LTE-M", "LoRaWAN", "Sigfox", "Wi-Fi", "Bluetooth", "Ethernet", "RS-485/Modbus", "ELTRES", "LTE/5G"]),
            ("url", "製品ページ URL", "https://", null),
            ("note", "メモ (価格・用途・技適など)", "", null),
        ]);
        if (v is null || v["name"].Length == 0) return;
        var rec = new DeviceRecord
        {
            Source = "手動登録",
            SourceName = "手動登録",
            Name = v["name"],
            Vendor = v["vendor"],
            Model = v["name"],
            Category = v["category"],
            Connectivity = v["connectivity"],
            Url = v["url"] == "https://" ? "" : v["url"],
            Note = v["note"],
            Country = "",
            RegisteredAt = DateTimeOffset.Now,
            Operator = _state.Operator,
        };
        var store = _state.Store(_store.SelectedIndex == 1 ? StoreKind.Sql : StoreKind.File);
        try
        {
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            await store.SaveDeviceAsync(rec);
            await store.LogAsync(new OperationRecord { At = DateTimeOffset.Now, Operator = _state.Operator, Machine = Environment.MachineName, Action = "機器の手動登録", Detail = $"{rec.Vendor} {rec.Name} ({rec.Category})" });
            await LoadCollectedAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "登録できませんでした", ex);
        }
    }
}
