using System.Text.Json;
using LumberAiSim.Core.Model;

namespace LumberAiSim.Core.Simulation;

/// <summary>
/// 構築例の入力 (シナリオ)。会社の規模・既存 IT と、何をどのクラウドでどの規模で作るか。
/// 既定値は「木材建材の販売と住宅販売を手がける大規模な企業」の目安 (調査した統計を参考に置いた値で、利用者が変える前提)。
/// </summary>
public sealed class Scenario
{
    public string Name { get; set; } = "新しい構築例";
    public string Note { get; set; } = "";

    // ---- 会社プロファイル ----
    public int Employees { get; set; } = 3000;

    /// <summary>年間の住宅引渡戸数。</summary>
    public int AnnualHouses { get; set; } = 8000;

    /// <summary>建材流通の年間売上 (億円)。</summary>
    public double MaterialSalesBillionJpy { get; set; } = 2000;

    public int Offices { get; set; } = 60;
    public int Showrooms { get; set; } = 80;
    public int Warehouses { get; set; } = 10;

    /// <summary>製材・プレカット・集成材などの工場数。</summary>
    public int Factories { get; set; } = 6;

    /// <summary>同時に進行する施工現場数。</summary>
    public int ActiveSites { get; set; } = 1500;

    /// <summary>オンプレ | IaaS(AWS) | IaaS(Azure) | SaaS</summary>
    public string CoreSystem { get; set; } = "オンプレ";

    /// <summary>なし | Salesforce | Dynamics 365 | kintone | 独自</summary>
    public string Crm { get; set; } = "Salesforce";

    /// <summary>なし | E3 | E5</summary>
    public string M365Plan { get; set; } = "E3";

    /// <summary>なし | AWS | Azure | 両方</summary>
    public string ExistingCloud { get; set; } = "なし";

    // ---- 構築の選択 ----
    /// <summary>Azure | AWS | マルチ</summary>
    public string Cloud { get; set; } = "Azure";

    /// <summary>標準 | 高性能 | 低コスト | 国産 | ローカル</summary>
    public string LlmTier { get; set; } = "標準";

    public List<string> PatternIds { get; set; } = [];

    /// <summary>AI を使う利用者数。</summary>
    public int Users { get; set; } = 500;

    public double QueriesPerUserPerDay { get; set; } = 8;
    public int DocumentsPerMonth { get; set; } = 2000;
    public int PagesPerDoc { get; set; } = 10;
    public int ImagesPerDay { get; set; } = 500;

    /// <summary>IoT 機器の台数 (カテゴリ → 台数)。</summary>
    public Dictionary<string, int> IotDevices { get; set; } = [];

    /// <summary>IoT 機器 1 台の送信間隔 (秒)。</summary>
    public int IotIntervalSec { get; set; } = 300;

    /// <summary>IoT メッセージ 1 通の大きさ (バイト)。</summary>
    public int IotMessageBytes { get; set; } = 1024;

    /// <summary>単一 | 冗長</summary>
    public string Availability { get; set; } = "単一";

    /// <summary>データを日本国内に置く。</summary>
    public bool ResidencyJapan { get; set; } = true;

    /// <summary>なし | VPN | 専用線 50Mbps | 専用線 100Mbps | 専用線 1Gbps</summary>
    public string HybridLink { get; set; } = "なし";

    /// <summary>ローカル LLM・学習に使う GPU ノード数。</summary>
    public int GpuNodes { get; set; } = 0;

    /// <summary>運用に充てる人員 (FTE)。</summary>
    public double OpsFte { get; set; } = 1.0;

    /// <summary>為替 (1 USD = ? JPY)。null なら最新のダウンロード値、無ければ設定の既定値。</summary>
    public double? FxUsdJpy { get; set; }

    /// <summary>効果試算: 利用者 1 人 1 月の削減時間。null ならパターンの既定値。</summary>
    public double? HoursSavedPerUserPerMonth { get; set; }

    public int TotalIotDevices => IotDevices.Values.Sum();

    public int IotDeviceCount(string? category) =>
        string.IsNullOrEmpty(category) ? TotalIotDevices : IotDevices.TryGetValue(category, out var n) ? n : 0;

    public bool IsHybrid => HybridLink != "なし";

    public bool IsRedundant => Availability == "冗長";

    public string ToJson() => JsonSerializer.Serialize(this, Definition.Json);

    public static Scenario FromJson(string json) => JsonSerializer.Deserialize<Scenario>(json, Definition.Json) ?? new Scenario();

    public Scenario Clone() => FromJson(ToJson());

    public static readonly string[] Clouds = ["Azure", "AWS", "マルチ"];
    public static readonly string[] LlmTiers = ["標準", "高性能", "低コスト", "国産", "ローカル"];
    public static readonly string[] CoreSystems = ["オンプレ", "IaaS(AWS)", "IaaS(Azure)", "SaaS"];
    public static readonly string[] Crms = ["なし", "Salesforce", "Dynamics 365", "kintone", "独自"];
    public static readonly string[] M365Plans = ["なし", "E3", "E5"];
    public static readonly string[] ExistingClouds = ["なし", "AWS", "Azure", "両方"];
    public static readonly string[] Availabilities = ["単一", "冗長"];
    public static readonly string[] HybridLinks = ["なし", "VPN", "専用線 50Mbps", "専用線 100Mbps", "専用線 1Gbps"];
}
