using System.Text;
using LumberAiSim.Core;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.App.Tabs;

/// <summary>
/// ⑨定義: 定義ファイル (JSON) の取り込み (検査 → 違いの確認 → 適用)、出典の一節の確認 (要確認の札・確認済みにする・一節の修正)、
/// 情報源の編集 (追加・変更・無効化)、前の版へ戻す、現在の定義の書き出し、事前調査で確かめきれなかったことの表示。
/// </summary>
public sealed class DefinitionTab : UserControl
{
    private readonly AppState _state;
    private readonly TextBox _info = Ui.ReadOnlyText();
    private readonly ListView _facts = Ui.List(("出典 id", 110), ("状態", 150), ("種類", 50), ("述べていること", 420), ("URL", 420));
    private readonly CheckBox _onlyReview = new() { Text = "要確認だけ", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly ListView _sources = Ui.List(("id", 160), ("情報源", 300), ("種類", 110), ("グループ", 70), ("有効", 50), ("URL", 500));
    private readonly ListView _versions = Ui.List(("版", 60), ("日時", 130), ("操作", 100), ("理由", 300), ("要約", 500));
    private readonly TextBox _notes = Ui.ReadOnlyText();

    public DefinitionTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _onlyReview.CheckedChanged += (_, _) => FillFacts();
        _facts.DoubleClick += (_, _) =>
        {
            if (_facts.SelectedItems.Count == 1 && _facts.SelectedItems[0].Tag is FactDef f) Ui.Open(f.Url);
        };

        var outer = new TabControl { Dock = DockStyle.Fill, Font = Ui.Base };

        // 1. 概要・取り込み
        var p1 = new TabPage("定義の取り込み・書き出し") { UseVisualStyleBackColor = true };
        p1.Controls.Add(_info);
        p1.Controls.Add(Ui.Bar(
            Ui.Button("定義ファイルを取り込む…", async (_, _) => await ImportAsync()),
            Ui.Button("現在の定義を書き出す…", (_, _) => Export()),
            Ui.Button("埋め込みの定義 (v1) を書き出す…", (_, _) => ExportBundled()),
            Ui.Note("取り込みは 検査 → 違いの確認 → 適用。誤りがあれば何も変えない。版はファイルの履歴 (SQL Server を使う設定ならそちらにも) に残る")));

        // 2. 出典
        var p2 = new TabPage("出典の一節 (要確認の処理)") { UseVisualStyleBackColor = true };
        p2.Controls.Add(_facts);
        p2.Controls.Add(Ui.Bar(_onlyReview,
            Ui.Button("確認済みにする (定義はこのまま)", (_, _) => Acknowledge()),
            Ui.Button("一節・内容・URL を直す (新しい版)", async (_, _) => await EditFactAsync()),
            Ui.Note("⑦で出典ページを取り直すと、一節が載っていない出典が「要確認」になる。ダブルクリックでページを開く")));

        // 3. 情報源
        var p3 = new TabPage("情報源の編集") { UseVisualStyleBackColor = true };
        p3.Controls.Add(_sources);
        p3.Controls.Add(Ui.Bar(
            Ui.Button("追加…", async (_, _) => await EditSourceAsync(null)),
            Ui.Button("編集…", async (_, _) => await EditSourceAsync(SelectedSource)),
            Ui.Button("有効/無効を切り替え", async (_, _) => await ToggleSourceAsync()),
            Ui.Button("削除", async (_, _) => await DeleteSourceAsync()),
            Ui.Note("種類: rss / azure-prices / aws-prices / frankfurter / hf-models / github-releases / json-list / giteki / device-list / page-list / html-table。変更は新しい版として履歴に残る")));

        // 4. 版
        var p4 = new TabPage("版の履歴と元に戻す") { UseVisualStyleBackColor = true };
        p4.Controls.Add(_versions);
        p4.Controls.Add(Ui.Bar(
            Ui.Button("ファイルの履歴を読む", async (_, _) => await LoadVersionsAsync(StoreKind.File)),
            Ui.Button("SQL Server の履歴を読む", async (_, _) => await LoadVersionsAsync(StoreKind.Sql)),
            Ui.Button("この版に戻す (新しい版として)", async (_, _) => await RevertAsync())));

        // 5. 調査メモ
        var p5 = new TabPage("事前調査で確かめきれなかったこと") { UseVisualStyleBackColor = true };
        p5.Controls.Add(_notes);

        outer.TabPages.AddRange([p1, p2, p3, p4, p5]);
        Controls.Add(outer);
        _state.DefinitionChanged += FillAll;
        _state.FactsChanged += FillFacts;
        FillAll();
    }

    private void FillAll()
    {
        var d = _state.Definition;
        _info.Text = string.Join("\r\n",
            $"現在の定義: v{d.Version} ({(_state.Definitions.UsingBundled ? "埋め込み (事前調査 2026-10-24)" : _state.Definitions.CurrentPath)})",
            $"出典確認日: {d.CapturedAt}",
            $"メモ: {d.Note}",
            "",
            DefinitionDiff.Counts(d),
            $"セグメント {d.Segments.Count} ・ 教訓 {d.Lessons.Count} ・ 調査メモ {d.ResearchNotes.Count}",
            "",
            "定義ファイルの形: research/SCHEMA.md (調査結果の書式) を research/build_definitions.py で 1 つの JSON にまとめたもの。",
            "取り込み時の検査: id の重複、出典 (factRef) の参照切れ、セグメント・層・数量規則・課金モデル・情報源の種類の値、URL の https。");
        FillFacts();
        FillSources();
        _notes.Text = string.Join("\r\n", d.ResearchNotes.Select((n, i) => $"{i + 1}. {n}"));
    }

    private void FillFacts()
    {
        var d = _state.Definition;
        _facts.BeginUpdate();
        _facts.Items.Clear();
        foreach (var f in d.Facts.Where(f => !_onlyReview.Checked || _state.Facts.NeedsReview(f.Id)))
        {
            var status = _state.Facts.StatusText(f.Id);
            var item = new ListViewItem([f.Id, status, f.Kind, f.Ja, f.Url]) { Tag = f, ToolTipText = f.Anchor, UseItemStyleForSubItems = false };
            if (_state.Facts.NeedsReview(f.Id)) item.SubItems[1].BackColor = Ui.NgBack;
            else if (status.StartsWith("一致", StringComparison.Ordinal)) item.SubItems[1].BackColor = Ui.OkBack;
            _facts.Items.Add(item);
        }
        _facts.EndUpdate();
    }

    private void FillSources()
    {
        _sources.BeginUpdate();
        _sources.Items.Clear();
        foreach (var s in _state.Definition.Sources)
            _sources.Items.Add(new ListViewItem([s.Id, s.Name, s.Kind, s.Group, s.Enabled ? "○" : "×", s.Url]) { Tag = s, ToolTipText = s.Description });
        _sources.EndUpdate();
    }

    private FactDef? SelectedFact => _facts.SelectedItems.Count == 1 ? _facts.SelectedItems[0].Tag as FactDef : null;
    private SourceDef? SelectedSource => _sources.SelectedItems.Count == 1 ? _sources.SelectedItems[0].Tag as SourceDef : null;

    private async Task ApplyAsync(Definition next, string action, string reason)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var sql = _state.Settings.PriceSource == "Sql" || _state.Settings.HistoryView == "Sql" ? _state.SqlStore : null;
            var r = await _state.Definitions.ApplyAsync(_state.Definition, next, action, reason, _state.Operator, _state.FileStore, sql);
            _state.ReplaceDefinition(r.Definition);
            var msg = $"v{r.Definition.Version} にした。\n{r.Record.Summary}";
            if (r.StoreErrors.Count > 0) msg += "\n\n" + string.Join("\n", r.StoreErrors);
            Ui.Info(this, "定義の更新", msg);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "定義を更新できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task ImportAsync()
    {
        using var dlg = new OpenFileDialog { Filter = "定義 (JSON)|*.json" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Definition next;
        try
        {
            next = Definition.Parse(await File.ReadAllTextAsync(dlg.FileName));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or IOException)
        {
            Ui.Error(this, "読めませんでした", ex);
            return;
        }
        var check = DefinitionValidator.Validate(next);
        if (!check.Ok)
        {
            TextDialog.Show(this, "定義に誤りがあるため取り込まない", string.Join("\n", check.Errors));
            return;
        }
        var diff = DefinitionDiff.Compute(_state.Definition, next);
        var lines = diff.Lines().ToList();
        var text = (lines.Count == 0 ? "内容の違いなし" : string.Join("\n", lines)) + (check.Warnings.Count > 0 ? "\n\n注意:\n" + string.Join("\n", check.Warnings.Take(30)) : "");
        if (!Ui.Confirm(this, "取り込む前の確認", $"現在 v{_state.Definition.Version} → 新しい版 v{_state.Definition.Version + 1}\n\n{text}\n\n適用しますか。")) return;
        var reason = Prompt.Show(this, "取り込み", "理由 (履歴に残す)", $"{Path.GetFileName(dlg.FileName)} を取り込み") ?? "";
        await ApplyAsync(next, "取り込み", reason);
    }

    private void Export()
    {
        using var dlg = new SaveFileDialog { Filter = "定義 (JSON)|*.json", FileName = $"definitions_v{_state.Definition.Version}.json" };
        if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, _state.Definition.ToJson(), new UTF8Encoding(false));
    }

    private void ExportBundled()
    {
        using var dlg = new SaveFileDialog { Filter = "定義 (JSON)|*.json", FileName = "definitions_bundled_v1.json" };
        if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, Definition.Bundled().ToJson(), new UTF8Encoding(false));
    }

    private void Acknowledge()
    {
        if (SelectedFact is not { } f) return;
        if (!_state.Facts.Facts.TryGetValue(f.Id, out var e) || e.Found) return;
        e.AcknowledgedAt = DateTimeOffset.Now;
        _state.SaveFacts();
    }

    private async Task EditFactAsync()
    {
        if (SelectedFact is not { } f) return;
        var v = FormDialog.Show(this, $"出典 {f.Id} を直す", [
            ("anchor", "一節 (ページ本文にそのまま載っている文字列)", f.Anchor, null),
            ("ja", "述べていること (日本語)", f.Ja, null),
            ("url", "URL", f.Url, null),
            ("kind", "種類", f.Kind, ["html", "pdf", "json"]),
            ("date", "日付 (yyyy-MM-dd)", f.Date, null),
        ]);
        if (v is null) return;
        var next = _state.Definition.Clone();
        var target = next.Facts.First(x => x.Id == f.Id);
        target.Anchor = v["anchor"];
        target.Ja = v["ja"];
        target.Url = v["url"];
        target.Kind = v["kind"];
        target.Date = v["date"];
        await ApplyAsync(next, "一節の更新", $"{f.Id} を修正");
        if (_state.Facts.Facts.TryGetValue(f.Id, out var e)) e.AcknowledgedAt = DateTimeOffset.Now;
        _state.SaveFacts();
    }

    private async Task EditSourceAsync(SourceDef? s)
    {
        var v = FormDialog.Show(this, s is null ? "情報源を追加" : $"情報源 {s.Id} を編集", [
            ("id", "id (英数字・ハイフン)", s?.Id ?? "", null),
            ("name", "名前", s?.Name ?? "", null),
            ("kind", "種類", s?.Kind ?? "rss", DefinitionValidator.SourceKinds),
            ("group", "グループ", s?.Group ?? "news", ["news", "price", "stat", "reg", "device", "paper", "model"]),
            ("url", "URL", s?.Url ?? "https://", null),
            ("publisher", "発行元", s?.Publisher ?? "", null),
            ("trust", "信頼の根拠", s?.Trust ?? "", null),
            ("keywords", "絞り込む語 (カンマ区切り、空 = 全件)", string.Join(", ", s?.Keywords ?? []), null),
            ("params", "追加設定 (key=value; key=value)", string.Join("; ", (s?.Params ?? []).Select(kv => $"{kv.Key}={kv.Value}")), null),
            ("description", "説明", s?.Description ?? "", null),
        ]);
        if (v is null || v["id"].Length == 0 || v["url"].Length == 0) return;
        var next = _state.Definition.Clone();
        var target = next.Sources.FirstOrDefault(x => x.Id == (s?.Id ?? v["id"]));
        if (target is null)
        {
            target = new SourceDef();
            next.Sources.Add(target);
        }
        target.Id = v["id"];
        target.Name = v["name"];
        target.Kind = v["kind"];
        target.Group = v["group"];
        target.Url = v["url"];
        target.Publisher = v["publisher"];
        target.Trust = v["trust"];
        target.Keywords = v["keywords"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        target.Params = v["params"].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].Trim(), p => p[1].Trim());
        target.Description = v["description"];
        await ApplyAsync(next, "情報源の編集", $"{target.Id} を{(s is null ? "追加" : "変更")}");
    }

    private async Task ToggleSourceAsync()
    {
        if (SelectedSource is not { } s) return;
        var next = _state.Definition.Clone();
        var t = next.Sources.First(x => x.Id == s.Id);
        t.Enabled = !t.Enabled;
        await ApplyAsync(next, "情報源の編集", $"{s.Id} を{(t.Enabled ? "有効" : "無効")}に");
    }

    private async Task DeleteSourceAsync()
    {
        if (SelectedSource is not { } s) return;
        if (!Ui.Confirm(this, "情報源の削除", $"{s.Name} を定義から削除する (履歴は残る)。よいですか。")) return;
        var next = _state.Definition.Clone();
        next.Sources.RemoveAll(x => x.Id == s.Id);
        await ApplyAsync(next, "情報源の編集", $"{s.Id} を削除");
    }

    private async Task LoadVersionsAsync(StoreKind kind)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.Store(kind);
            if (kind == StoreKind.Sql) await store.EnsureReadyAsync();
            _versions.BeginUpdate();
            _versions.Items.Clear();
            foreach (var v in await store.ListDefinitionVersionsAsync())
                _versions.Items.Add(new ListViewItem([$"v{v.Version}", v.AppliedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), v.Action, v.Reason, v.Summary.Split('\n')[0]]) { Tag = (store, v), ToolTipText = v.Summary });
            _versions.EndUpdate();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "履歴を読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task RevertAsync()
    {
        if (_versions.SelectedItems.Count != 1 || _versions.SelectedItems[0].Tag is not (IHistoryStore store, DefinitionVersionRecord v)) return;
        try
        {
            var json = await store.LoadDefinitionJsonAsync(v);
            if (json is null) return;
            var next = Definition.Parse(json);
            if (!Ui.Confirm(this, "元に戻す", $"v{v.Version} ({v.Action}) の内容を、新しい版 v{_state.Definition.Version + 1} として適用する。よいですか。")) return;
            await ApplyAsync(next, "元に戻す", $"v{v.Version} の内容に戻す");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "戻せませんでした", ex);
        }
    }
}
