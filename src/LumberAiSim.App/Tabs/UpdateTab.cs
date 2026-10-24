using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ⑦情報の手動更新: クラウド・AI ベンダーの更新情報、価格表 (Azure 小売価格 API / AWS Price List)、為替、官公庁の新着、
/// IoT 機器名 (総務省 技適 Web-API・機器カタログ・メーカーページ)、論文 (arXiv)、モデル (Hugging Face)、定義の出典ページを、
/// 利用者が選んで「ファイルへ」「SQL Server へ」「両方へ」ダウンロードする。自動では取りに行かない。
/// </summary>
public sealed class UpdateTab : UserControl
{
    private readonly AppState _state;
    private readonly ListView _sources = Ui.List(("情報源", 320), ("発行元", 120), ("信頼の根拠", 170), ("種類", 110), ("前回 (ファイル)", 200), ("前回 (SQL Server)", 200));
    private readonly TextBox _log = Ui.ReadOnlyText(mono: true);
    private readonly ListView _results = Ui.List(("情報源", 260), ("保存先", 80), ("結果", 70), ("要約", 600));
    private readonly ListView _items = Ui.List(("公開日", 86), ("新着", 40), ("項目", 480), ("札", 90), ("一致した語", 160), ("情報源", 200));
    private readonly ListView _devices = Ui.List(("新", 30), ("機器名 (型式)", 240), ("事業者", 200), ("無線設備の種別", 240), ("番号", 110), ("年月日", 90), ("情報源", 200));
    private readonly CheckBox _onlyRelated = new() { Text = "語に当たるものと新着だけ", Checked = true, AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly List<Control> _runButtons = [];
    private readonly Button _cancelButton;
    private CancellationTokenSource? _cts;
    private List<DownloadOutcome> _last = [];

    private static readonly (string Key, string Name)[] Groups =
    [
        ("news", "クラウド・AI ベンダー・官公庁の更新情報"),
        ("price", "価格表 (Azure 小売価格 API・AWS Price List)"),
        ("stat", "為替・統計"),
        ("reg", "規制・制度の新着"),
        ("device", "IoT 機器名 (技適 Web-API・カタログ・メーカーページ)"),
        ("paper", "論文 (arXiv)"),
        ("model", "モデル・ツール (Hugging Face・GitHub)"),
        ("page", "定義の出典ページ (一節を確認)"),
    ];

    public UpdateTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _sources.CheckBoxes = true;
        _items.DoubleClick += (_, _) =>
        {
            if (_items.SelectedItems.Count == 1 && _items.SelectedItems[0].Tag is FeedItem i && i.Link.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Ui.Open(i.Link);
        };
        _onlyRelated.CheckedChanged += (_, _) => FillItems();

        var toFile = Ui.Button("ファイルへダウンロード", async (_, _) => await RunAsync([StoreKind.File]));
        var toSql = Ui.Button("SQL Server へダウンロード", async (_, _) => await RunAsync([StoreKind.Sql]));
        var toBoth = Ui.Button("両方へダウンロード", async (_, _) => await RunAsync([StoreKind.File, StoreKind.Sql]));
        _cancelButton = Ui.Button("中止", (_, _) => _cts?.Cancel());
        _cancelButton.Enabled = false;
        _runButtons.AddRange([toFile, toSql, toBoth]);

        var selectBar = Ui.Bar(Ui.Label("選択:"));
        foreach (var (key, name) in Groups)
        {
            var k = key;
            selectBar.Controls.Add(Ui.Button(name.Split(' ')[0], (_, _) => CheckGroup(k)));
        }
        selectBar.Controls.Add(Ui.Button("すべて", (_, _) => CheckAll(true)));
        selectBar.Controls.Add(Ui.Button("解除", (_, _) => CheckAll(false)));
        selectBar.Controls.Add(Ui.Button("SQL Server の前回を読む", async (_, _) => await LoadSqlLatestAsync()));
        var bar1 = Ui.Bar(Ui.Label("選んだ情報源を"), toFile, toSql, toBoth, _cancelButton);

        var right = Ui.Split(Orientation.Horizontal, 0.45f);
        right.Panel1.Controls.Add(_log);
        right.Panel2.Controls.Add(_results);
        var top = Ui.Split(Orientation.Vertical, 0.55f);
        top.Panel1.Controls.Add(_sources);
        top.Panel2.Controls.Add(right);

        var lower = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };
        var itemPanel = new Panel { Dock = DockStyle.Fill };
        itemPanel.Controls.Add(_items);
        itemPanel.Controls.Add(Ui.Bar(Ui.Label("今回の新着・語に当たる項目・価格改定 (ダブルクリックで出典を開く)", bold: true), _onlyRelated));
        var p1 = new TabPage("項目") { UseVisualStyleBackColor = true };
        p1.Controls.Add(itemPanel);
        var devPanel = new Panel { Dock = DockStyle.Fill };
        devPanel.Controls.Add(_devices);
        devPanel.Controls.Add(Ui.Bar(Ui.Label("今回拾った IoT 機器名 (技適 Web-API・カタログ・ページ抽出)。保存先の一覧は④", bold: true)));
        var p2 = new TabPage("IoT 機器名") { UseVisualStyleBackColor = true };
        p2.Controls.Add(devPanel);
        lower.TabPages.Add(p1);
        lower.TabPages.Add(p2);

        var split = Ui.Split(Orientation.Horizontal, 0.55f);
        split.Panel1.Controls.Add(top);
        split.Panel2.Controls.Add(lower);
        Controls.Add(split);
        Controls.Add(selectBar);
        Controls.Add(bar1);

        _state.DefinitionChanged += () => _ = FillSourcesAsync();
        _ = FillSourcesAsync();
        _log.Text = "ここでの取得はすべて手動です。起動時や定期的に自動で取りに行くことはありません。\r\n"
                    + "取得した本文は、選んだ保存先 (ファイル = データフォルダ、SQL Server = 設定の接続先) に履歴として残り、保存先ごとに前回分と比べます。\r\n"
                    + "価格表は t_price (SQL Server) / history\\prices (ファイル) に入り、⑥の単価に使われます。IoT 機器名は t_device / history\\devices.jsonl に蓄えます。\r\n"
                    + "出典ページは、定義の一節がまだ載っているかを確かめ、無ければ「要確認」にします。定義そのものは自動では変えません (⑨で手動で直す)。\r\n";
    }

    private List<SourceDef> AllSources() => CommandLine.AllSources(_state.Definition);

    private async Task FillSourcesAsync()
    {
        var sources = AllSources();
        var latest = new Dictionary<string, DownloadRecord>();
        try
        {
            foreach (var r in await _state.FileStore.ListDownloadsAsync(max: 10000))
                if (!latest.ContainsKey(r.SourceId)) latest[r.SourceId] = r;
        }
        catch (IOException)
        {
        }
        _sources.BeginUpdate();
        _sources.Items.Clear();
        _sources.Groups.Clear();
        foreach (var (key, name) in Groups) _sources.Groups.Add(new ListViewGroup(key, $"{name} ({sources.Count(s => s.Group == key)})"));
        foreach (var s in sources)
        {
            latest.TryGetValue(s.Id, out var f);
            var grp = _sources.Groups[s.Group] ?? _sources.Groups["news"];
            var item = new ListViewItem([s.Name, s.Publisher, s.Trust, KindName(s.Kind), Brief(f), ""], grp)
            {
                Tag = s,
                ToolTipText = s.Url + (s.Description.Length > 0 ? "\n" + s.Description : "") + (s.Keywords.Count > 0 ? "\n絞り込む語: " + string.Join(", ", s.Keywords) : ""),
                Checked = s.Group is "news" or "price" or "stat" or "device",
            };
            _sources.Items.Add(item);
        }
        _sources.EndUpdate();
    }

    public static string KindName(string k) => k switch
    {
        "rss" => "RSS / Atom",
        "page" => "出典ページ",
        "pdf" => "PDF",
        "azure-prices" => "Azure 価格 API",
        "aws-prices" => "AWS 価格 JSON",
        "frankfurter" => "為替 API",
        "hf-models" => "Hugging Face",
        "github-releases" => "GitHub リリース",
        "json-list" => "JSON 一覧",
        "giteki" => "技適 Web-API",
        "device-list" => "機器カタログ",
        "page-list" => "ページ抽出",
        "html-table" => "HTML の表",
        _ => k,
    };

    private static string Brief(DownloadRecord? r) =>
        r is null ? "未取得" : $"{r.FetchedAt.ToLocalTime():MM/dd HH:mm} {r.Change}";

    private void CheckGroup(string g)
    {
        foreach (ListViewItem i in _sources.Items) i.Checked = i.Tag is SourceDef s && s.Group == g;
    }

    private void CheckAll(bool on)
    {
        foreach (ListViewItem i in _sources.Items) i.Checked = on;
    }

    private void Log(string s) => _log.AppendText(s + "\r\n");

    private async Task LoadSqlLatestAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.SqlStore;
            await store.EnsureReadyAsync();
            var latest = new Dictionary<string, DownloadRecord>();
            foreach (var r in await store.ListDownloadsAsync(max: 10000))
                if (!latest.ContainsKey(r.SourceId)) latest[r.SourceId] = r;
            foreach (ListViewItem i in _sources.Items)
                if (i.Tag is SourceDef s) i.SubItems[5].Text = Brief(latest.GetValueOrDefault(s.Id));
            Log($"SQL Server ({store.Location}) の前回分を読みました。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "SQL Server を読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task RunAsync(StoreKind[] kinds)
    {
        var selected = _sources.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (SourceDef)i.Tag!).ToList();
        if (selected.Count == 0)
        {
            Ui.Info(this, "ダウンロード", "情報源を 1 つ以上選んでください。");
            return;
        }
        var where = string.Join(" と ", kinds.Select(StoreNames.Name));
        var big = selected.Count(s => s.Kind is "azure-prices" or "aws-prices");
        if (!Ui.Confirm(this, "手動ダウンロード", $"{selected.Count} 件の情報源をダウンロードし、{where}に履歴を残します。{(big > 0 ? $"\n価格表 {big} 件は数百 KB〜数 MB で、数十秒〜数分かかります。" : "")}\nよろしいですか。")) return;

        _cts = new CancellationTokenSource();
        foreach (var b in _runButtons) b.Enabled = false;
        _cancelButton.Enabled = true;
        _log.Clear();
        Log($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} 手動ダウンロード開始 ({selected.Count} 件 → {where})");
        var stores = kinds.Select(_state.Store).ToList();
        var progress = new Progress<string>(Log);
        try
        {
            using var fetcher = new HttpFetcher(_state.Settings.MaxDownloadMb);
            var svc = new DownloadService(fetcher, _state.Definition, _state.Operator);
            _last = await Task.Run(() => svc.RunAsync(selected, stores, progress, _cts.Token));
            foreach (var o in _last.Where(o => o.Payload.Checks.Count > 0).GroupBy(o => o.Source.Id).Select(g => g.First()))
                _state.Facts.Update(o.Payload.Checks, o.Record!.FetchedAt, o.Store);
            _state.SaveFacts();
            var ok = _last.Count(o => o.Ok);
            Log($"{DateTime.Now:HH:mm:ss} 終了: 成功 {ok} / 失敗 {_last.Count - ok} ・ 価格 {_last.Sum(o => o.Payload.Prices.Count):#,0} 件 ・ 機器名 {_last.Sum(o => o.Payload.Devices.Count):#,0} 件");
        }
        catch (OperationCanceledException)
        {
            Log("中止しました (それまでに取得した分は保存済み)。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log("エラー: " + ex.Message);
            Ui.Error(this, "ダウンロードできませんでした", ex);
        }
        finally
        {
            foreach (var b in _runButtons) b.Enabled = true;
            _cancelButton.Enabled = false;
            _cts.Dispose();
            _cts = null;
        }
        FillResults();
        FillItems();
        FillDevices();
        await FillSourcesAsync();
        if (kinds.Contains(StoreKind.Sql)) await LoadSqlLatestAsync();
    }

    private void FillResults()
    {
        _results.BeginUpdate();
        _results.Items.Clear();
        foreach (var o in _last)
        {
            var change = o.StoreError is not null ? "保存失敗" : o.Record?.Change ?? "";
            var summary = o.StoreError ?? (o.Record?.Error is { } e ? e : o.Record?.Summary ?? "");
            var item = new ListViewItem([o.Source.Name, StoreNames.Name(o.Store), change, summary]) { UseItemStyleForSubItems = false, ToolTipText = summary };
            item.SubItems[2].BackColor = change switch
            {
                "変化なし" => Ui.OkBack,
                "変化あり" or "初回" => Ui.CondBack,
                _ => Ui.NgBack,
            };
            _results.Items.Add(item);
        }
        _results.EndUpdate();
        Ui.AutoWidth(_results);
    }

    private void FillItems()
    {
        var rows = _last.GroupBy(o => o.Source.Id).Select(g => g.First())
            .SelectMany(o => o.Payload.Items.Select(i => (o.Source, Item: i)))
            .Where(x => !_onlyRelated.Checked || x.Item.IsNew || x.Item.MatchedKeywords.Count > 0 || x.Item.Tag.Length > 0)
            .OrderByDescending(x => x.Item.IsNew).ThenByDescending(x => x.Item.MatchedKeywords.Count > 0).ThenByDescending(x => x.Item.Published)
            .Take(3000);
        _items.BeginUpdate();
        _items.Items.Clear();
        foreach (var (src, i) in rows)
        {
            var item = new ListViewItem([i.Published?.ToLocalTime().ToString("yyyy-MM-dd") ?? "", i.IsNew ? "新" : "", i.Title, i.Tag, string.Join(", ", i.MatchedKeywords), src.Name])
            {
                Tag = i,
                ToolTipText = i.Summary,
                UseItemStyleForSubItems = false,
            };
            if (i.IsNew) item.SubItems[1].BackColor = Ui.CondBack;
            if (i.Tag is "値上げ") item.SubItems[3].ForeColor = Ui.Ng;
            if (i.Tag is "値下げ") item.SubItems[3].ForeColor = Ui.Ok;
            _items.Items.Add(item);
        }
        _items.EndUpdate();
    }

    private void FillDevices()
    {
        var rows = _last.GroupBy(o => o.Source.Id).Select(g => g.First()).SelectMany(o => o.Payload.Devices.Select(d => (o.Source, Device: d)))
            .OrderByDescending(x => x.Device.IsNew).ThenBy(x => x.Device.Vendor, StringComparer.Ordinal).Take(5000);
        _devices.BeginUpdate();
        _devices.Items.Clear();
        foreach (var (src, d) in rows)
        {
            var item = new ListViewItem([d.IsNew ? "新" : "", d.Name, d.Vendor, d.Radio, d.CertNo, d.CertDate, src.Name]) { Tag = d, ToolTipText = d.Note, UseItemStyleForSubItems = false };
            if (d.IsNew) item.SubItems[0].BackColor = Ui.CondBack;
            _devices.Items.Add(item);
        }
        _devices.EndUpdate();
    }
}
