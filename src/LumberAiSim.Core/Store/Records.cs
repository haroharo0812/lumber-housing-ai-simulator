namespace LumberAiSim.Core.Store;

/// <summary>保存先の種類。ファイルと SQL Server は別々に、利用者が選んだ方へだけ保存する。</summary>
public enum StoreKind
{
    File,
    Sql,
}

public static class StoreNames
{
    public static string Name(StoreKind k) => k == StoreKind.File ? "ファイル" : "SQL Server";
}

/// <summary>手動ダウンロード 1 回分の記録 (どの情報源を・いつ・誰が・何が変わったか)。</summary>
public sealed class DownloadRecord
{
    /// <summary>保存先の中で一意な鍵 (ファイル: 時刻_情報源、SQL Server: download_id)。</summary>
    public string Key { get; set; } = "";

    public StoreKind Store { get; set; }
    public string SourceId { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string SourceKind { get; set; } = "";
    public string SourceGroup { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }
    public int HttpStatus { get; set; }
    public string ContentType { get; set; } = "";
    public long Bytes { get; set; }

    /// <summary>比較に使うハッシュ (公開ページは正規化した本文、それ以外は取得したバイト列)。</summary>
    public string Sha256 { get; set; } = "";

    public string? PrevSha256 { get; set; }

    /// <summary>初回 | 変化なし | 変化あり | 要確認 | 失敗</summary>
    public string Change { get; set; } = "";

    public string Summary { get; set; } = "";
    public string? Error { get; set; }
    public string Operator { get; set; } = "";
    public string Machine { get; set; } = "";
    public int DefinitionVersion { get; set; }

    public int ItemCount { get; set; }
    public int NewItemCount { get; set; }
    public int MatchedCount { get; set; }
    public int PriceCount { get; set; }
    public int PriceChangedCount { get; set; }
    public int DeviceCount { get; set; }
    public int FactTotal { get; set; }
    public int FactMissing { get; set; }

    /// <summary>ファイル保存のときの本文ファイル (データフォルダからの相対パス)。</summary>
    public string? ContentPath { get; set; }

    public bool Succeeded => Error is null && HttpStatus is >= 200 and < 300;
}

/// <summary>出典ページの一節を探した結果 1 件。</summary>
public sealed class FactCheckRecord
{
    public string FactId { get; set; } = "";
    public string Url { get; set; } = "";
    public bool Found { get; set; }

    /// <summary>見つからなかったとき、一節の語を多く含む行 (人が確かめるための候補)。</summary>
    public List<string> Nearest { get; set; } = [];
}

/// <summary>更新情報・論文・モデル・価格変更などの 1 件。</summary>
public sealed class FeedItem
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Link { get; set; } = "";
    public DateTimeOffset? Published { get; set; }
    public string Summary { get; set; } = "";
    public string Category { get; set; } = "";

    /// <summary>目立たせたい札 (価格改定、提供終了、新モデル など)。</summary>
    public string Tag { get; set; } = "";

    public List<string> MatchedKeywords { get; set; } = [];

    /// <summary>前回のダウンロードには無かった。</summary>
    public bool IsNew { get; set; }
}

/// <summary>価格表の 1 行 (Azure 小売価格 API のメーター、AWS Price List の価格ディメンション)。</summary>
public sealed class PriceRecord
{
    public string Key { get; set; } = "";
    public string DownloadKey { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>azure | aws</summary>
    public string Provider { get; set; } = "";

    public string Service { get; set; } = "";
    public string Product { get; set; } = "";
    public string Sku { get; set; } = "";
    public string Meter { get; set; } = "";
    public string Region { get; set; } = "";
    public string Unit { get; set; } = "";
    public double Price { get; set; }
    public string Currency { get; set; } = "";
    public string EffectiveDate { get; set; } = "";
    public bool IsNew { get; set; }
    public bool IsChanged { get; set; }
    public double? PrevPrice { get; set; }

    /// <summary>同じメーターを前回分と結び付ける鍵。</summary>
    public string PriceKey => $"{Provider}|{Service}|{Product}|{Sku}|{Meter}|{Region}|{Currency}";
}

/// <summary>IoT 機器の 1 件 (技適の検索結果、機器カタログ、ページから拾った名前、手動登録)。</summary>
public sealed class DeviceRecord
{
    public string Key { get; set; } = "";
    public string? DownloadKey { get; set; }

    /// <summary>技適 Web-API | 機器カタログ | ページ抽出 | 手動登録 | 定義</summary>
    public string Source { get; set; } = "";

    public string SourceName { get; set; } = "";
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Model { get; set; } = "";
    public string Category { get; set; } = "";
    public string Connectivity { get; set; } = "";

    /// <summary>無線設備の種別 (技適) など。</summary>
    public string Radio { get; set; } = "";

    public string CertNo { get; set; } = "";
    public string CertDate { get; set; } = "";
    public string Country { get; set; } = "";
    public string Url { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTimeOffset RegisteredAt { get; set; }
    public string Operator { get; set; } = "";
    public bool IsNew { get; set; }

    /// <summary>同じ機器を前回分と結び付ける鍵。</summary>
    public string DeviceKey => string.IsNullOrEmpty(CertNo) ? $"{Vendor}|{Name}|{Model}" : $"{CertNo}|{Name}";
}

/// <summary>時系列の値 1 件 (為替レートなど)。</summary>
public sealed class StatRecord
{
    public string Key { get; set; } = "";
    public string DownloadKey { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }

    /// <summary>USD/JPY など。</summary>
    public string Series { get; set; } = "";

    public string Period { get; set; } = "";
    public double Value { get; set; }
    public string Unit { get; set; } = "";
    public string Note { get; set; } = "";
}

/// <summary>保存した構築例 (シナリオ) の記録。本文 (入力と結果) は JSON で持つ。</summary>
public sealed class ScenarioRecord
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset SavedAt { get; set; }
    public string Operator { get; set; } = "";
    public string Cloud { get; set; } = "";
    public List<string> Patterns { get; set; } = [];
    public double MonthlyJpy { get; set; }
    public double InitialJpy { get; set; }
    public double FxUsdJpy { get; set; }
    public int DefinitionVersion { get; set; }
    public string Note { get; set; } = "";

    /// <summary>ファイル保存のとき、本文 JSON の相対パス。</summary>
    public string? FilePath { get; set; }
}

/// <summary>SQL Server の t_scenario_component に入れる部品表の 1 行。</summary>
public sealed record ScenarioComponentRow(string ComponentId, string Name, string Cloud, string Layer, string Kind, double Qty, string Unit,
    double UnitPrice, string Currency, double MonthlyJpy, double InitialJpy, string Basis, string PriceSource);

/// <summary>定義の版の記録。</summary>
public sealed class DefinitionVersionRecord
{
    public string Key { get; set; } = "";
    public int Version { get; set; }
    public DateTimeOffset AppliedAt { get; set; }
    public string Operator { get; set; } = "";

    /// <summary>取り込み | 一節の更新 | 情報源の編集 | 元に戻す | 初期</summary>
    public string Action { get; set; } = "";

    public string Reason { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string? FilePath { get; set; }
}

/// <summary>操作の記録 (いつ・誰が・何をしたか)。</summary>
public sealed class OperationRecord
{
    public DateTimeOffset At { get; set; }
    public string Operator { get; set; } = "";
    public string Machine { get; set; } = "";
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>1 回のダウンロードで取り出したもの一式。</summary>
public sealed class DownloadPayload
{
    public IReadOnlyList<FactCheckRecord> Checks { get; init; } = [];
    public IReadOnlyList<FeedItem> Items { get; init; } = [];
    public IReadOnlyList<PriceRecord> Prices { get; init; } = [];
    public IReadOnlyList<DeviceRecord> Devices { get; init; } = [];
    public IReadOnlyList<StatRecord> Stats { get; init; } = [];

    public static readonly DownloadPayload Empty = new();
}

/// <summary>履歴の保存先。ファイル版と SQL Server 版が同じ形で読み書きできる。</summary>
public interface IHistoryStore
{
    StoreKind Kind { get; }

    /// <summary>保存先の場所 (フォルダ、またはサーバー/データベース名)。</summary>
    string Location { get; }

    /// <summary>フォルダ・データベース・表が無ければ作る。</summary>
    Task EnsureReadyAsync(CancellationToken ct = default);

    Task SaveDownloadAsync(DownloadRecord record, byte[]? content, DownloadPayload payload, CancellationToken ct = default);

    /// <summary>その情報源の、成功した最新のダウンロード。</summary>
    Task<DownloadRecord?> LatestAsync(string sourceId, CancellationToken ct = default);

    Task<List<DownloadRecord>> ListDownloadsAsync(string? sourceId = null, int max = 500, CancellationToken ct = default);

    Task<byte[]?> LoadContentAsync(DownloadRecord record, CancellationToken ct = default);

    Task<List<FeedItem>> LoadItemsAsync(DownloadRecord record, CancellationToken ct = default);

    Task<List<FactCheckRecord>> LoadFactChecksAsync(DownloadRecord record, CancellationToken ct = default);

    Task<List<PriceRecord>> LoadPricesAsync(DownloadRecord record, CancellationToken ct = default);

    /// <summary>成功したダウンロードから、メーターごとの最新の単価 (シミュレーションの単価に使う)。</summary>
    Task<List<PriceRecord>> LatestPricesAsync(CancellationToken ct = default);

    Task<List<DeviceRecord>> ListDevicesAsync(int max = 5000, CancellationToken ct = default);

    /// <summary>手動で登録した機器を残す。</summary>
    Task SaveDeviceAsync(DeviceRecord device, CancellationToken ct = default);

    Task<List<StatRecord>> ListStatsAsync(string? series = null, int max = 500, CancellationToken ct = default);

    Task SaveScenarioAsync(ScenarioRecord record, string json, IReadOnlyList<ScenarioComponentRow> rows, CancellationToken ct = default);

    Task<List<ScenarioRecord>> ListScenariosAsync(int max = 500, CancellationToken ct = default);

    Task<string?> LoadScenarioJsonAsync(ScenarioRecord record, CancellationToken ct = default);

    Task SaveDefinitionVersionAsync(DefinitionVersionRecord record, string json, CancellationToken ct = default);

    Task<List<DefinitionVersionRecord>> ListDefinitionVersionsAsync(CancellationToken ct = default);

    Task<string?> LoadDefinitionJsonAsync(DefinitionVersionRecord record, CancellationToken ct = default);

    Task LogAsync(OperationRecord record, CancellationToken ct = default);

    Task<List<OperationRecord>> ListOperationsAsync(int max = 500, CancellationToken ct = default);
}
