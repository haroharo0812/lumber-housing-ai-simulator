using System.Globalization;
using System.Text;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ⑧履歴: ファイル / SQL Server それぞれに残した履歴 (ダウンロード・価格・機器名・為替/統計・構築例・定義の版・操作) を読む。
/// ダウンロードは前回分との差分、保存した本文、項目・一節の確認結果を確かめられる。
/// </summary>
public sealed class HistoryTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _store = Ui.Combo(["ファイル", "SQL Server"], 110);
    private readonly ComboBox _kind = Ui.Combo(["ダウンロード", "価格 (最新値)", "IoT 機器名", "為替・統計", "構築例", "定義の版", "操作"], 130);
    private readonly ComboBox _source = Ui.Combo(["(すべて)"], 300);
    private readonly ListView _list = Ui.List(("日時", 130), ("対象", 300), ("結果", 80), ("要約", 560), ("操作者", 90));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly Label _where = Ui.Note("");
    private List<DownloadRecord> _downloads = [];

    public HistoryTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _store.SelectedIndex = state.Settings.HistoryView == "Sql" ? 1 : 0;
        _kind.SelectedIndexChanged += (_, _) => _source.Enabled = _kind.SelectedIndex == 0;
        _list.SelectedIndexChanged += async (_, _) => await ShowDetailAsync();
        _list.DoubleClick += async (_, _) => await CompareAsync();

        var buttons = Ui.Bar(
            Ui.Button("前回と比べる", async (_, _) => await CompareAsync()),
            Ui.Button("保存した本文を開く", async (_, _) => await OpenContentAsync()),
            Ui.Button("項目・価格・機器名・一節の結果を一覧", async (_, _) => await ShowItemsAsync()),
            Ui.Button("この版の定義を書き出す", async (_, _) => await ExportDefinitionAsync()),
            Ui.Button("データフォルダを開く", (_, _) =>
            {
                Directory.CreateDirectory(_state.DataRoot);
                Ui.Open(_state.DataRoot);
            }));
        var detailPanel = new Panel { Dock = DockStyle.Fill };
        detailPanel.Controls.Add(_detail);
        detailPanel.Controls.Add(buttons);

        var split = Ui.Split(Orientation.Horizontal, 0.58f);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(detailPanel);
        Controls.Add(split);
        Controls.Add(Ui.Bar(Ui.Label("保存先"), _store, Ui.Label("種類"), _kind, Ui.Label("情報源"), _source,
            Ui.Button("読み込む", async (_, _) => await LoadAsync()), _where));
        _state.DefinitionChanged += FillSources;
        FillSources();
    }

    private StoreKind Kind => _store.SelectedIndex == 1 ? StoreKind.Sql : StoreKind.File;

    private void FillSources()
    {
        _source.Items.Clear();
        _source.Items.Add("(すべて)");
        foreach (var s in CommandLine.AllSources(_state.Definition)) _source.Items.Add(new SourceItem(s.Id, s.Name));
        _source.SelectedIndex = 0;
    }

    private sealed record SourceItem(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>画面を開いたときに一度だけ、ファイルの履歴を読む (SQL Server は「読み込む」を押したときだけ)。</summary>
    public async Task LoadFileHistoryOnceAsync()
    {
        if (Kind == StoreKind.File && _list.Items.Count == 0) await LoadAsync();
    }

    public async Task LoadAsync()
    {
        var store = _state.Store(Kind);
        _where.Text = $"{StoreNames.Name(Kind)}: {store.Location}";
        _list.BeginUpdate();
        _list.Items.Clear();
        _downloads = [];
        try
        {
            Cursor = Cursors.WaitCursor;
            if (Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            switch (_kind.SelectedIndex)
            {
                case 0:
                    var sid = (_source.SelectedItem as SourceItem)?.Id;
                    _downloads = await store.ListDownloadsAsync(sid, 3000);
                    foreach (var r in _downloads)
                    {
                        var item = new ListViewItem([r.FetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), r.SourceName, r.Change, r.Error ?? r.Summary, r.Operator]) { Tag = r, UseItemStyleForSubItems = false };
                        item.SubItems[2].BackColor = r.Change switch { "変化なし" => Ui.OkBack, "変化あり" or "初回" => Ui.CondBack, _ => Ui.NgBack };
                        _list.Items.Add(item);
                    }
                    break;
                case 1:
                    foreach (var p in (await store.LatestPricesAsync()).OrderBy(p => p.Provider, StringComparer.Ordinal).ThenBy(p => p.Service, StringComparer.Ordinal).ThenBy(p => p.Product, StringComparer.Ordinal).ThenBy(p => p.Meter, StringComparer.Ordinal).Take(5000))
                        _list.Items.Add(new ListViewItem([p.FetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), $"{p.Provider} {p.Service} / {p.Product}", p.IsChanged ? "改定" : p.IsNew ? "新" : "", $"{p.Meter} = {p.Price.ToString("#,0.########", CultureInfo.InvariantCulture)} {p.Currency}/{p.Unit} ({p.Region}, {p.EffectiveDate})", ""]) { Tag = p });
                    break;
                case 2:
                    foreach (var d in await store.ListDevicesAsync(10000))
                        _list.Items.Add(new ListViewItem([d.RegisteredAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), $"{d.Vendor} {d.Name}", d.IsNew ? "新" : "", $"{d.Source} ・ {d.Category} {d.Radio} {d.CertNo} {d.CertDate} ・ {d.SourceName}", d.Operator]) { Tag = d });
                    break;
                case 3:
                    foreach (var s in await store.ListStatsAsync(null, 2000))
                        _list.Items.Add(new ListViewItem([s.FetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), s.Series, "", $"{s.Value} {s.Unit} ({s.Period}) {s.Note}", ""]) { Tag = s });
                    break;
                case 4:
                    foreach (var s in await store.ListScenariosAsync(2000))
                        _list.Items.Add(new ListViewItem([s.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), s.Name, s.Cloud, $"月額 {Ui.Yen(s.MonthlyJpy)} ・ 初期+導入 {Ui.Yen(s.InitialJpy)} ・ {string.Join(",", s.Patterns)} ・ 定義 v{s.DefinitionVersion}", s.Operator]) { Tag = s });
                    break;
                case 5:
                    foreach (var v in await store.ListDefinitionVersionsAsync())
                        _list.Items.Add(new ListViewItem([v.AppliedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), $"v{v.Version} {v.Action}", v.Action, v.Reason + " / " + v.Summary.Split('\n')[0], v.Operator]) { Tag = v });
                    break;
                default:
                    foreach (var o in await store.ListOperationsAsync(3000))
                        _list.Items.Add(new ListViewItem([o.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), o.Action, "", o.Detail, o.Operator]) { Tag = o });
                    break;
            }
            _detail.Text = $"{_list.Items.Count} 件";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _detail.Text = $"{StoreNames.Name(Kind)} を読めませんでした: {ex.Message}";
        }
        finally
        {
            _list.EndUpdate();
            Cursor = Cursors.Default;
        }
    }

    private object? Selected => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag : null;

    private async Task ShowDetailAsync()
    {
        var sb = new StringBuilder();
        switch (Selected)
        {
            case DownloadRecord r:
                sb.AppendLine($"【{r.SourceName}】 {r.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} ・ {r.Change} ・ 保存先 {StoreNames.Name(r.Store)} (鍵 {r.Key})");
                sb.AppendLine($"URL: {r.Url}");
                sb.AppendLine($"HTTP {r.HttpStatus} ・ {r.ContentType} ・ {r.Bytes:#,0} バイト ・ 定義 v{r.DefinitionVersion} ・ {r.Operator}@{r.Machine}");
                sb.AppendLine($"SHA-256: {r.Sha256}");
                sb.AppendLine($"前回:    {r.PrevSha256 ?? "(なし)"}");
                if (r.ContentPath is not null) sb.AppendLine($"本文: {Path.Combine(_state.DataRoot, r.ContentPath)}");
                sb.AppendLine().AppendLine(r.Error ?? r.Summary);
                sb.AppendLine($"項目 {r.ItemCount} (新着 {r.NewItemCount}・語に当たる {r.MatchedCount}) ・ 価格 {r.PriceCount} (新/改定 {r.PriceChangedCount}) ・ 機器名 {r.DeviceCount}");
                if (r.FactTotal > 0)
                {
                    sb.AppendLine().AppendLine($"一節の確認: {r.FactTotal - r.FactMissing}/{r.FactTotal} 一致");
                    try
                    {
                        foreach (var c in (await _state.Store(r.Store).LoadFactChecksAsync(r)).Where(c => !c.Found))
                        {
                            var f = _state.Definition.Fact(c.FactId);
                            sb.AppendLine($"× [{c.FactId}] {f?.Ja}").AppendLine($"   一節: \"{f?.Anchor}\"");
                            foreach (var n in c.Nearest) sb.AppendLine("   近い行: " + n);
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        sb.AppendLine("確認結果を読めませんでした: " + ex.Message);
                    }
                }
                break;
            case PriceRecord p:
                sb.AppendLine($"{p.Provider} ・ {p.Service} ・ {p.Product} ・ SKU {p.Sku}");
                sb.AppendLine($"メーター: {p.Meter}");
                sb.AppendLine($"単価: {p.Price.ToString("#,0.########", CultureInfo.InvariantCulture)} {p.Currency} / {p.Unit} ・ {p.Region} ・ 発効 {p.EffectiveDate} ・ 取得 {p.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}");
                if (p.PrevPrice is { } pp) sb.AppendLine($"前回: {pp.ToString("#,0.########", CultureInfo.InvariantCulture)}");
                sb.AppendLine($"鍵: {p.PriceKey}");
                break;
            case DeviceRecord d:
                sb.AppendLine($"【{d.Vendor} {d.Name}】 {d.Source} ・ {d.SourceName}");
                sb.AppendLine($"型式 {d.Model} ・ カテゴリ {d.Category} ・ 通信 {d.Connectivity} ・ 無線設備の種別 {d.Radio}");
                sb.AppendLine($"番号 {d.CertNo} ・ 年月日 {d.CertDate} ・ 国 {d.Country} ・ 登録 {d.RegisteredAt.ToLocalTime():yyyy-MM-dd HH:mm} {d.Operator}");
                if (d.Url.Length > 0) sb.AppendLine("URL: " + d.Url);
                if (d.Note.Length > 0) sb.AppendLine(d.Note);
                break;
            case StatRecord s:
                sb.AppendLine($"{s.Series} = {s.Value} {s.Unit} ({s.Period}) ・ 取得 {s.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}").AppendLine(s.Note);
                break;
            case ScenarioRecord sc:
                sb.AppendLine($"{sc.Name} ・ {sc.Cloud} ・ {sc.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm} {sc.Operator} ・ 定義 v{sc.DefinitionVersion} ・ 為替 {sc.FxUsdJpy}");
                sb.AppendLine($"月額 {Ui.Yen(sc.MonthlyJpy)} ・ 初期+導入 {Ui.Yen(sc.InitialJpy)}");
                sb.AppendLine("パターン: " + string.Join(", ", sc.Patterns));
                if (sc.Note.Length > 0) sb.AppendLine("メモ: " + sc.Note);
                sb.AppendLine().AppendLine("⑥の「保存した構築例を読む」で開ける。");
                break;
            case DefinitionVersionRecord v:
                sb.AppendLine($"v{v.Version} ・ {v.Action} ・ {v.AppliedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} ・ {v.Operator}");
                sb.AppendLine("理由: " + v.Reason);
                sb.AppendLine("SHA-256: " + v.Sha256);
                sb.AppendLine().AppendLine(v.Summary);
                break;
            case OperationRecord o:
                sb.AppendLine($"{o.At.ToLocalTime():yyyy-MM-dd HH:mm:ss} {o.Action} ・ {o.Operator}@{o.Machine}");
                sb.AppendLine(o.Detail);
                break;
        }
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private async Task CompareAsync()
    {
        if (Selected is not DownloadRecord r || !r.Succeeded) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.Store(r.Store);
            var older = _downloads.Where(d => d.SourceId == r.SourceId && d.Succeeded && d.FetchedAt < r.FetchedAt).OrderByDescending(d => d.FetchedAt).FirstOrDefault()
                        ?? (await store.ListDownloadsAsync(r.SourceId, 2000)).Where(d => d.Succeeded && d.FetchedAt < r.FetchedAt).OrderByDescending(d => d.FetchedAt).FirstOrDefault();
            if (older is null)
            {
                Ui.Info(this, "前回と比べる", "この保存先には、これより前の取得がありません。");
                return;
            }
            var a = await store.LoadContentAsync(older);
            var b = await store.LoadContentAsync(r);
            if (a is null || b is null)
            {
                Ui.Info(this, "前回と比べる", "本文が残っていません。");
                return;
            }
            DiffDialog.Show(this, $"{r.SourceName}: {older.FetchedAt.ToLocalTime():MM/dd HH:mm} → {r.FetchedAt.ToLocalTime():MM/dd HH:mm}", Analyzer.ComparableText(r.SourceKind, a), Analyzer.ComparableText(r.SourceKind, b));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "比べられませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task OpenContentAsync()
    {
        if (Selected is not DownloadRecord r) return;
        if (r.Store == StoreKind.File && r.ContentPath is not null)
        {
            var p = Path.Combine(_state.DataRoot, r.ContentPath);
            if (File.Exists(p)) Ui.Open(Path.GetDirectoryName(p)!);
            return;
        }
        try
        {
            var b = await _state.Store(r.Store).LoadContentAsync(r);
            if (b is null) return;
            var text = Analyzer.ComparableText(r.SourceKind, b);
            TextDialog.Show(this, $"{r.SourceName} (SQL Server 鍵 {r.Key})", text.Length > 2_000_000 ? text[..2_000_000] + "\n… (省略)" : text, mono: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "本文を読めませんでした", ex);
        }
    }

    private async Task ShowItemsAsync()
    {
        if (Selected is not DownloadRecord r) return;
        try
        {
            var store = _state.Store(r.Store);
            var sb = new StringBuilder();
            var items = await store.LoadItemsAsync(r);
            sb.AppendLine($"保存した項目 {items.Count} 件");
            foreach (var i in items.Take(2000))
                sb.AppendLine($"{(i.IsNew ? "[新] " : "")}{i.Published?.ToLocalTime():yyyy-MM-dd} {i.Title} {i.Tag} ({string.Join(",", i.MatchedKeywords)})\n    {i.Link}");
            var prices = await store.LoadPricesAsync(r);
            if (prices.Count > 0)
            {
                sb.AppendLine().AppendLine($"価格 {prices.Count} 件 (改定 {prices.Count(p => p.IsChanged)}・新 {prices.Count(p => p.IsNew)})");
                foreach (var p in prices.Where(p => p.IsChanged || p.IsNew).Take(500)) sb.AppendLine($"  {(p.IsChanged ? "改定" : "新")} {p.Product} / {p.Meter}: {p.PrevPrice?.ToString("#,0.####", CultureInfo.InvariantCulture) ?? "-"} → {p.Price.ToString("#,0.####", CultureInfo.InvariantCulture)} {p.Currency}");
            }
            var devices = (await store.ListDevicesAsync(50000)).Where(d => d.DownloadKey == r.Key).ToList();
            if (devices.Count > 0)
            {
                sb.AppendLine().AppendLine($"機器名 {devices.Count} 件");
                foreach (var d in devices.Take(2000)) sb.AppendLine($"  {(d.IsNew ? "[新] " : "")}{d.Vendor} {d.Name} {d.Radio} {d.CertNo} {d.CertDate}");
            }
            var checks = await store.LoadFactChecksAsync(r);
            if (checks.Count > 0)
            {
                sb.AppendLine().AppendLine($"一節の確認 {checks.Count} 件");
                foreach (var c in checks) sb.AppendLine($"{(c.Found ? "○" : "×")} {c.FactId}");
            }
            TextDialog.Show(this, $"{r.SourceName} {r.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}", sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "読めませんでした", ex);
        }
    }

    private async Task ExportDefinitionAsync()
    {
        if (Selected is not DefinitionVersionRecord v) return;
        try
        {
            var json = await _state.Store(Kind).LoadDefinitionJsonAsync(v);
            if (json is null) return;
            using var dlg = new SaveFileDialog { Filter = "定義 (JSON)|*.json", FileName = $"definitions_v{v.Version}.json" };
            if (dlg.ShowDialog(this) == DialogResult.OK) await File.WriteAllTextAsync(dlg.FileName, json, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "書き出せませんでした", ex);
        }
    }
}
