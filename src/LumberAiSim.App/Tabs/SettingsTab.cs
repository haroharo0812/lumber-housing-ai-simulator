using System.Globalization;
using LumberAiSim.Core.Store;
using Microsoft.Data.SqlClient;

namespace LumberAiSim.App.Tabs;

/// <summary>⑩設定: データフォルダ・SQL Server の接続先・単価の参照元・為替と人月の既定値など。SQL Server にはここのボタンを押したときだけつなぐ。</summary>
public sealed class SettingsTab : UserControl
{
    private readonly AppState _state;
    private readonly TextBox _root = new() { Width = 520 };
    private readonly TextBox _conn = new() { Width = 720 };
    private readonly TextBox _operator = new() { Width = 200 };
    private readonly NumericUpDown _maxMb = Ui.Number(64, 4, 512);
    private readonly ComboBox _view = Ui.Combo(["ファイル", "SQL Server"], 120);
    private readonly ComboBox _priceSource = Ui.Combo(["ファイル", "SQL Server", "使わない (定義の既定単価だけ)"], 220);
    private readonly NumericUpDown _fx = Ui.Number(150, 50, 400, 2, 90, 0.5m);
    private readonly NumericUpDown _personMonth = Ui.Number(1_200_000, 100_000, 10_000_000, 0, 120, 50_000);
    private readonly NumericUpDown _hourly = Ui.Number(4_000, 500, 100_000, 0, 90, 500);
    private readonly TextBox _status = Ui.ReadOnlyText();

    public SettingsTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;

        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(8) };
        void Row(string label, Control c, Control? extra = null)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 8, 3) });
            table.Controls.Add(c);
            table.Controls.Add(extra ?? new Label { AutoSize = true });
        }
        Row("データフォルダ", _root, Ui.Button("選ぶ…", (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _state.DataRoot };
            if (dlg.ShowDialog(this) == DialogResult.OK) _root.Text = dlg.SelectedPath;
        }));
        Row("SQL Server 接続文字列", _conn);
        Row("操作者名 (履歴に残す)", _operator);
        Row("1 ファイルの取得上限 (MB)", _maxMb, Ui.Note("AWS の価格表は 0.1〜2 MB、Azure は 1 ページ 1,000 件を全ページまとめる"));
        Row("履歴タブの既定の表示元", _view);
        Row("構築例の単価に使う価格表", _priceSource, Ui.Note("⑦でダウンロードした最新値。無いメーターは定義の既定単価"));
        Row("為替の既定値 (1 USD = ? JPY)", _fx, Ui.Note("⑦で為替をダウンロードした値があればそちらを優先"));
        Row("人月単価 (円)", _personMonth, Ui.Note("導入工程の費用"));
        Row("時間あたり人件費 (円)", _hourly, Ui.Note("効果試算 (削減時間 × 単価)"));

        var bar = Ui.Bar(
            Ui.Button("保存", (_, _) => Save()),
            Ui.Button("SQL Server 接続テスト", async (_, _) => await TestAsync()),
            Ui.Button("SQL Server を準備 (DB と表を作る)", async (_, _) => await PrepareAsync()),
            Ui.Button("データフォルダを開く", (_, _) =>
            {
                Directory.CreateDirectory(_state.DataRoot);
                Ui.Open(_state.DataRoot);
            }));

        Controls.Add(_status);
        Controls.Add(bar);
        Controls.Add(table);
        LoadValues();
    }

    private void LoadValues()
    {
        var s = _state.Settings;
        _root.Text = s.DataRoot;
        _root.PlaceholderText = s.EffectiveDataRoot + " (空欄 = 既定)";
        _conn.Text = s.ConnectionString;
        _operator.Text = s.Operator;
        _operator.PlaceholderText = Environment.UserName;
        _maxMb.Value = Math.Clamp(s.MaxDownloadMb, 4, 512);
        _view.SelectedIndex = s.HistoryView == "Sql" ? 1 : 0;
        _priceSource.SelectedIndex = s.PriceSource switch { "Sql" => 1, "None" => 2, _ => 0 };
        _fx.Value = (decimal)Math.Clamp(s.DefaultUsdJpy, 50, 400);
        _personMonth.Value = (decimal)Math.Clamp(s.PersonMonthJpy, 100_000, 10_000_000);
        _hourly.Value = (decimal)Math.Clamp(s.HourlyCostJpy, 500, 100_000);
        _status.Text = string.Join("\r\n",
            "設定ファイル: " + _state.SettingsPath,
            "データフォルダ: " + _state.DataRoot,
            "  downloads\\        ダウンロードした本文 (情報源ごと・取得日時のファイル名)",
            "  history\\          履歴 (downloads.jsonl・devices.jsonl・stats.jsonl・scenarios.jsonl・definitions.jsonl・operations.jsonl・checks\\・items\\・prices\\)",
            "  scenarios\\        保存した構築例 (入力と結果の JSON)",
            "  definitions\\      現在の定義 current.json と版の履歴 history\\",
            "  state\\            出典の一節の最新の確認結果 (要確認の札)",
            "",
            "SQL Server: アプリの起動時にはつながない。「SQL Server へダウンロード」「SQL Server へ保存」など、使う操作のときだけ接続する。",
            "  表: t_download (本文は GZip 圧縮)・t_fact_check・t_feed_item・t_price・t_device・t_stat・t_scenario・t_scenario_component・t_definition_version・t_operation_log",
            "  作成スクリプト: db\\01_create_schema.sql (このボタンで流すのと同じ内容)");
    }

    private void Save()
    {
        try
        {
            _ = new SqlConnectionStringBuilder(_conn.Text);
        }
        catch (ArgumentException ex)
        {
            Ui.Error(this, "接続文字列が正しくありません", ex);
            return;
        }
        var s = _state.Settings;
        var rootChanged = s.DataRoot != _root.Text.Trim();
        s.DataRoot = _root.Text.Trim();
        s.ConnectionString = _conn.Text.Trim();
        s.Operator = _operator.Text.Trim();
        s.MaxDownloadMb = (int)_maxMb.Value;
        s.HistoryView = _view.SelectedIndex == 1 ? "Sql" : "File";
        s.PriceSource = _priceSource.SelectedIndex switch { 1 => "Sql", 2 => "None", _ => "File" };
        s.DefaultUsdJpy = (double)_fx.Value;
        s.PersonMonthJpy = (double)_personMonth.Value;
        s.HourlyCostJpy = (double)_hourly.Value;
        _state.SaveSettings();
        if (rootChanged) _state.ReloadAfterSettings();
        LoadValues();
        Ui.Info(this, "設定", "保存しました。");
    }

    private async Task TestAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var v = await new SqlHistoryStore(_conn.Text).TestAsync();
            _status.Text = $"接続できました: {v}\r\n\r\n" + _status.Text;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = $"接続できませんでした: {ex.Message}\r\n\r\n" + _status.Text;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task PrepareAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = new SqlHistoryStore(_conn.Text);
            await store.EnsureReadyAsync();
            _status.Text = $"準備できました ({store.Location})。表が無ければ作成しました。\r\n\r\n" + _status.Text;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "SQL Server を準備できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }
}
