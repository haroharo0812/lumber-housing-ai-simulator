using System.Text.Json;

namespace LumberAiSim.Core;

/// <summary>
/// 利用者ごとの設定 (%APPDATA%\LumberAiSim\settings.json)。
/// 起動時に SQL Server やネットワークへは一切つながない。つなぐのは利用者がボタンを押したときだけ。
/// </summary>
public sealed class AppSettings
{
    /// <summary>SQL Server の接続文字列。</summary>
    public string ConnectionString { get; set; } =
        @"Server=.\SQLEXPRESS;Database=LumberAiSimDb;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=5;";

    /// <summary>ダウンロードしたファイル・履歴・定義・シナリオの置き場所 (空なら 既定 = ドキュメント\LumberAiSim)。</summary>
    public string DataRoot { get; set; } = "";

    /// <summary>履歴・価格・機器の表示元 (File | Sql)。</summary>
    public string HistoryView { get; set; } = "File";

    /// <summary>シミュレーションの単価に使う最新価格の参照元 (None | File | Sql)。None = 定義の既定単価だけ。</summary>
    public string PriceSource { get; set; } = "File";

    /// <summary>1 ファイルの取得上限 (MB)。AWS の価格表は 2 MB 前後、Azure の価格は 1 ページ 1,000 件。</summary>
    public int MaxDownloadMb { get; set; } = 64;

    /// <summary>操作者の名前 (履歴に残す。空なら Windows のユーザー名)。</summary>
    public string Operator { get; set; } = "";

    /// <summary>為替 (1 USD = ? JPY) の既定値。手動ダウンロードした最新レートがあればそちらを優先する。</summary>
    public double DefaultUsdJpy { get; set; } = 150.0;

    /// <summary>人月単価 (円)。導入工程の費用に使う。</summary>
    public double PersonMonthJpy { get; set; } = 1_200_000;

    /// <summary>効果試算に使う時間あたり人件費 (円)。</summary>
    public double HourlyCostJpy { get; set; } = 4_000;

    public string EffectiveDataRoot =>
        string.IsNullOrWhiteSpace(DataRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LumberAiSim")
            : Environment.ExpandEnvironmentVariables(DataRoot);

    public string EffectiveOperator => string.IsNullOrWhiteSpace(Operator) ? Environment.UserName : Operator;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LumberAiSim", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Model.Definition.Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // 壊れた設定は既定で起動する (元のファイルは .bak に残す)
            File.Copy(path, path + ".bak", overwrite: true);
        }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Model.Definition.Json));
        File.Move(tmp, path, overwrite: true);
    }
}
