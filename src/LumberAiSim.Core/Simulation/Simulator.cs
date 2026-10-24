using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Simulation;

/// <summary>部品表の 1 行。</summary>
public sealed class CostLine
{
    public string ComponentId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cloud { get; set; } = "";
    public string Layer { get; set; } = "";
    public string Kind { get; set; } = "";
    public List<string> PatternIds { get; set; } = [];
    public string QtyRule { get; set; } = "";
    public double Qty { get; set; }
    public string Unit { get; set; } = "";
    public double UnitPrice { get; set; }
    public string Currency { get; set; } = "";
    public double UnitPriceJpy { get; set; }
    public double MonthlyJpy { get; set; }
    public double InitialJpy { get; set; }
    public string Basis { get; set; } = "";
    public string PriceSource { get; set; } = "";
    public bool FromDownload { get; set; }
    public string Note { get; set; } = "";
    public bool IsQuote { get; set; }

    [JsonIgnore]
    public string QtyText => Qty >= 100 ? Qty.ToString("#,0", CultureInfo.InvariantCulture) : Qty.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>選んだパターンのうち、このクラウドで採用した変種。</summary>
public sealed class PlanPattern
{
    public string PatternId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cloud { get; set; } = "";
    public string VariantName { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<Hop> Hops { get; set; } = [];
    public List<BuildStep> BuildSteps { get; set; } = [];
    public List<string> ComponentIds { get; set; } = [];
    public double PersonMonths { get; set; }
    public double Months { get; set; }
}

/// <summary>導入工程の 1 フェーズ (複数パターンを合わせた後)。</summary>
public sealed class PlanPhase
{
    public string Name { get; set; } = "";
    public double Months { get; set; }
    public double PersonMonths { get; set; }
    public double CostJpy { get; set; }
    public List<string> Roles { get; set; } = [];
    public List<string> Deliverables { get; set; } = [];
}

/// <summary>シミュレーションの結果 (保存・表示・報告書に使う)。</summary>
public sealed class SimulationResult
{
    public Scenario Input { get; set; } = new();
    public DateTimeOffset At { get; set; }
    public int DefinitionVersion { get; set; }
    public double FxUsdJpy { get; set; }
    public string FxSource { get; set; } = "";
    public double PersonMonthJpy { get; set; }
    public double HourlyCostJpy { get; set; }
    public List<PlanPattern> Patterns { get; set; } = [];
    public List<CostLine> Lines { get; set; } = [];
    public List<PlanPhase> Phases { get; set; } = [];
    public List<ControlDef> Controls { get; set; } = [];
    public List<RiskDef> Risks { get; set; } = [];
    public List<string> RegulationIds { get; set; } = [];
    public List<string> CaseIds { get; set; } = [];
    public List<string> IotDeviceIds { get; set; } = [];
    public List<string> Notes { get; set; } = [];

    /// <summary>クラウド・SaaS・回線などの月額 (運用人員を含む)。</summary>
    public double MonthlyJpy { get; set; }

    /// <summary>初期費用 (機器・一時費用) 。導入工程の人件費は別に持つ。</summary>
    public double InitialJpy { get; set; }

    public double ImplementationJpy { get; set; }
    public double ImplementationMonths { get; set; }
    public double HoursSavedPerMonth { get; set; }
    public double BenefitJpyPerMonth { get; set; }
    public double? PaybackMonths { get; set; }

    [JsonIgnore]
    public double AnnualJpy => MonthlyJpy * 12;

    [JsonIgnore]
    public double FirstYearJpy => InitialJpy + ImplementationJpy + AnnualJpy;

    [JsonIgnore]
    public double ThreeYearJpy => InitialJpy + ImplementationJpy + MonthlyJpy * 36;

    public string ToJson() => JsonSerializer.Serialize(this, Definition.Json);

    public static SimulationResult FromJson(string json) => JsonSerializer.Deserialize<SimulationResult>(json, Definition.Json) ?? new SimulationResult();

    public IReadOnlyList<ScenarioComponentRow> Rows() =>
        Lines.Select(l => new ScenarioComponentRow(l.ComponentId, l.Name, l.Cloud, l.Layer, l.Kind, l.Qty, l.Unit, l.UnitPrice, l.Currency, l.MonthlyJpy, l.InitialJpy, l.Basis, l.PriceSource)).ToList();

    public static string Yen(double v) => "¥" + Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);

    public static string Man(double v)
    {
        var man = v / 10_000;
        return man >= 10_000 ? (man / 10_000).ToString("#,0.0", CultureInfo.InvariantCulture) + " 億円" : man.ToString("#,0", CultureInfo.InvariantCulture) + " 万円";
    }
}

/// <summary>
/// 構築例の計算。選んだパターンのクラウド別の変種を部品に展開し、数量規則とシナリオの規模から数量を決め、
/// 単価表 (最新価格 → 既定単価) で費用を出す。すべての計算は決定的で、同じ入力なら同じ結果になる。
/// </summary>
public static class Simulator
{
    public const int WorkDaysPerMonth = 21;
    public const double HoursPerMonth = 730;

    /// <summary>複数パターンで共有される部品 (重複して数えない)。</summary>
    private static readonly HashSet<string> SharedKinds = ["identity", "security", "monitor", "network", "data-lake", "integration", "api", "onprem", "copilot", "connectivity", "iot-hub", "stream", "device-mgmt", "digital-twin"];

    public static SimulationResult Run(Scenario s, Definition def, PriceBook prices, DateTimeOffset? at = null)
    {
        var r = new SimulationResult
        {
            Input = s.Clone(),
            At = at ?? DateTimeOffset.Now,
            DefinitionVersion = def.Version,
            FxUsdJpy = prices.FxUsdJpy,
            FxSource = prices.FxSource,
            PersonMonthJpy = prices.PersonMonthJpy,
            HourlyCostJpy = prices.HourlyCostJpy,
        };
        var lines = new Dictionary<string, CostLine>(StringComparer.Ordinal);
        var controls = new Dictionary<string, ControlDef>(StringComparer.Ordinal);
        var risks = new Dictionary<string, RiskDef>(StringComparer.Ordinal);
        var phases = new Dictionary<string, PlanPhase>(StringComparer.Ordinal);
        var phaseOrder = new List<string>();
        var useCaseNames = new HashSet<string>(StringComparer.Ordinal);
        var deviceCategories = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pid in s.PatternIds.Distinct(StringComparer.Ordinal))
        {
            var p = def.Pattern(pid);
            if (p is null)
            {
                r.Notes.Add($"パターン {pid} は定義に無いので飛ばした。");
                continue;
            }
            var clouds = s.Cloud == "マルチ" ? new[] { "Azure", "AWS" } : [s.Cloud];
            PatternVariant? v = null;
            foreach (var c in clouds)
            {
                v = p.Variant(c);
                if (v is not null) break;
            }
            v ??= p.Variants.FirstOrDefault();
            if (v is null)
            {
                r.Notes.Add($"{p.Name} に使える変種が無い。");
                continue;
            }
            if (s.Cloud != "マルチ" && v.Cloud != s.Cloud && v.Cloud is "Azure" or "AWS")
                r.Notes.Add($"{p.Name} は {s.Cloud} の変種が無いため {v.Cloud} 版で計算した。");

            var plan = new PlanPattern { PatternId = p.Id, Name = p.Name, Cloud = v.Cloud, VariantName = v.Name, Summary = p.Summary, Hops = v.Hops, BuildSteps = v.BuildSteps };
            foreach (var cref in v.Components)
            {
                if (!ConditionMet(cref.Condition, s)) continue;
                var comp = def.Component(cref.Ref);
                if (comp is null)
                {
                    r.Notes.Add($"部品 {cref.Ref} が定義に無い。");
                    continue;
                }
                var qty = Quantity(cref, comp, p, s);
                if (qty <= 0) continue;
                plan.ComponentIds.Add(comp.Id);
                var price = prices.Resolve(comp);
                var monthly = comp.Pricing.IsOneTime ? 0 : qty * price.UnitPriceJpy;
                var initial = comp.Pricing.IsOneTime ? qty * price.UnitPriceJpy : 0;
                if (lines.TryGetValue(comp.Id, out var line))
                {
                    if (!line.PatternIds.Contains(p.Id)) line.PatternIds.Add(p.Id);
                    if (SharedKinds.Contains(comp.Kind))
                    {
                        if (qty > line.Qty)
                        {
                            line.Qty = qty;
                            line.MonthlyJpy = monthly;
                            line.InitialJpy = initial;
                        }
                    }
                    else
                    {
                        line.Qty += qty;
                        line.MonthlyJpy += monthly;
                        line.InitialJpy += initial;
                    }
                    continue;
                }
                lines[comp.Id] = new CostLine
                {
                    ComponentId = comp.Id,
                    Name = comp.Name,
                    Cloud = comp.Cloud,
                    Layer = comp.Layer,
                    Kind = comp.Kind,
                    PatternIds = [p.Id],
                    QtyRule = cref.QtyRule + (Math.Abs(cref.Factor - 1) > 1e-9 ? $" ×{cref.Factor.ToString("0.###", CultureInfo.InvariantCulture)}" : ""),
                    Qty = qty,
                    Unit = comp.Pricing.Unit,
                    UnitPrice = price.UnitPrice,
                    Currency = price.Currency,
                    UnitPriceJpy = price.UnitPriceJpy,
                    MonthlyJpy = monthly,
                    InitialJpy = initial,
                    Basis = price.Basis,
                    PriceSource = price.Source,
                    FromDownload = price.FromDownload,
                    Note = cref.Note,
                    IsQuote = comp.Pricing.IsQuote,
                };
            }
            foreach (var c in p.Controls) controls.TryAdd(c.Title, c);
            foreach (var rk in p.Risks) risks.TryAdd(rk.Risk, rk);
            foreach (var ph in p.Phases)
            {
                var pm = ph.Months * ph.Roles.Sum(x => x.Fte);
                plan.PersonMonths += pm;
                plan.Months += ph.Months;
                if (!phases.TryGetValue(ph.Name, out var pp))
                {
                    pp = new PlanPhase { Name = ph.Name };
                    phases[ph.Name] = pp;
                    phaseOrder.Add(ph.Name);
                }
                pp.Months = Math.Max(pp.Months, ph.Months);
                pp.PersonMonths += pm;
                foreach (var role in ph.Roles.Select(x => $"{x.Role} {x.Fte.ToString("0.#", CultureInfo.InvariantCulture)}"))
                    if (!pp.Roles.Contains(role)) pp.Roles.Add(role);
                foreach (var d in ph.Deliverables) if (!pp.Deliverables.Contains(d)) pp.Deliverables.Add(d);
            }
            foreach (var u in p.UseCaseRefs.Select(def.UseCase).Where(u => u is not null)) useCaseNames.Add(u!.UseCase);
            foreach (var cat in p.IotDeviceCategories) deviceCategories.Add(cat);
            r.Patterns.Add(plan);
        }

        r.Lines = lines.Values.OrderBy(l => Array.IndexOf(DefinitionValidator.Layers, l.Layer)).ThenBy(l => l.Cloud, StringComparer.Ordinal).ThenByDescending(l => l.MonthlyJpy).ToList();
        r.Controls = controls.Values.OrderBy(c => c.Level switch { "必須" => 0, "推奨" => 1, _ => 2 }).ThenBy(c => c.Layer, StringComparer.Ordinal).ToList();
        r.Risks = risks.Values.ToList();
        r.Phases = phaseOrder.Select(n => phases[n]).ToList();
        foreach (var ph in r.Phases) ph.CostJpy = ph.PersonMonths * prices.PersonMonthJpy;
        r.ImplementationJpy = r.Phases.Sum(p => p.CostJpy);
        r.ImplementationMonths = r.Phases.Sum(p => p.Months);
        r.MonthlyJpy = r.Lines.Sum(l => l.MonthlyJpy);
        r.InitialJpy = r.Lines.Sum(l => l.InitialJpy);
        if (r.Lines.Any(l => l.IsQuote)) r.Notes.Add("「要見積」の部品は費用に含めていない: " + string.Join("、", r.Lines.Where(l => l.IsQuote).Select(l => l.Name)));

        // 関係する規制・事例・IoT 機器
        var today = DateOnly.FromDateTime(r.At.LocalDateTime);
        r.RegulationIds = def.Regulations
            .Where(g => g.AppliesTo.Count == 0 || g.AppliesTo.Any(useCaseNames.Contains) || g.Area is "AI" or "個人情報")
            .OrderBy(g => g.NextDate(today)?.Date ?? "9999", StringComparer.Ordinal).Select(g => g.Id).ToList();
        r.CaseIds = def.Cases.Where(c => useCaseNames.Contains(c.UseCase)).OrderByDescending(c => c.IsDomestic).ThenByDescending(c => c.Year, StringComparer.Ordinal).Select(c => c.Id).Take(40).ToList();
        r.IotDeviceIds = def.IotDevices.Where(d => deviceCategories.Contains(d.Category) || s.IotDevices.Keys.Contains(d.Category)).Select(d => d.Id).ToList();

        // 効果試算 (前提を明示した試算。断定ではない)
        var defaults = r.Patterns.Select(p => def.Pattern(p.PatternId)?.HoursSavedPerUserPerMonth ?? 0).Where(h => h > 0).OrderByDescending(h => h).ToList();
        var hoursPerUser = s.HoursSavedPerUserPerMonth ?? (defaults.Count == 0 ? 0 : defaults[0] + 0.5 * defaults.Skip(1).Sum());
        r.HoursSavedPerMonth = hoursPerUser * s.Users;
        r.BenefitJpyPerMonth = r.HoursSavedPerMonth * prices.HourlyCostJpy;
        var net = r.BenefitJpyPerMonth - r.MonthlyJpy;
        r.PaybackMonths = net > 0 ? (r.InitialJpy + r.ImplementationJpy) / net : null;
        if (s.PatternIds.Count == 0) r.Notes.Add("パターンが選ばれていない。");
        return r;
    }

    /// <summary>部品を入れる条件。</summary>
    public static bool ConditionMet(string condition, Scenario s)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        return condition.Split('|').Any(alt => alt.Split('&').All(c => One(c.Trim(), s)));

        static bool One(string c, Scenario s) => c switch
        {
            "" or "always" => true,
            "hybrid" => s.IsHybrid,
            "hybrid-vpn" => s.HybridLink == "VPN",
            "hybrid-50m" => s.HybridLink == "専用線 50Mbps",
            "hybrid-100m" => s.HybridLink == "専用線 100Mbps",
            "hybrid-1g" => s.HybridLink == "専用線 1Gbps",
            "hybrid-line" => s.HybridLink.StartsWith("専用線", StringComparison.Ordinal),
            "no-hybrid" => !s.IsHybrid,
            "redundant" => s.IsRedundant,
            "residency-japan" => s.ResidencyJapan,
            "m365" => s.M365Plan != "なし",
            "m365-e5" => s.M365Plan == "E5",
            "no-m365" => s.M365Plan == "なし",
            "iot" => s.TotalIotDevices > 0,
            "llm-standard" => s.LlmTier == "標準",
            "llm-high" => s.LlmTier == "高性能",
            "llm-low" => s.LlmTier == "低コスト",
            "llm-domestic" => s.LlmTier == "国産",
            "llm-local" or "gpu-local" => s.LlmTier == "ローカル",
            "llm-cloud" => s.LlmTier is "標準" or "高性能" or "低コスト",
            "gpu" => s.GpuNodes > 0 || s.LlmTier == "ローカル",
            "core-onprem" => s.CoreSystem == "オンプレ",
            "core-iaas" => s.CoreSystem.StartsWith("IaaS", StringComparison.Ordinal),
            "core-saas" => s.CoreSystem == "SaaS",
            _ when c.StartsWith("crm:", StringComparison.Ordinal) => s.Crm == c[4..],
            _ when c.StartsWith("iot:", StringComparison.Ordinal) => s.IotDeviceCount(c[4..]) > 0,
            _ when c.StartsWith("cloud:", StringComparison.Ordinal) => s.Cloud == c[6..] || s.Cloud == "マルチ",
            _ when c.StartsWith("existing:", StringComparison.Ordinal) => s.ExistingCloud == c[9..] || s.ExistingCloud == "両方",
            _ => true,
        };
    }

    /// <summary>数量規則から数量を出す (単価の単位に合わせる)。</summary>
    public static double Quantity(ComponentRef cref, ComponentDef comp, PatternDef p, Scenario s)
    {
        var parts = cref.QtyRule.Split(':', 2);
        var rule = parts[0];
        var arg = parts.Length > 1 ? parts[1] : "";
        var f = cref.Factor;
        var model = comp.Pricing.Model;
        var queries = s.Users * s.QueriesPerUserPerDay * WorkDaysPerMonth;
        var pages = (double)s.DocumentsPerMonth * s.PagesPerDoc;
        var devices = s.IotDeviceCount(arg.Length > 0 && rule == "iot-devices" ? arg : null);
        var msgsPerDay = s.TotalIotDevices * (86400.0 / Math.Max(1, s.IotIntervalSec));
        var msgsPerMonth = msgsPerDay * 30;
        double q = rule switch
        {
            "fixed" or "one" => f,
            "users" => s.Users * f,
            "queries" => queries * f,
            "tokens-in" => queries * p.Assumption("inputTokensPerQuery", 3000) / 1e6 * f,
            "tokens-out" => queries * p.Assumption("outputTokensPerQuery", 600) / 1e6 * f,
            "tokens-in-docs" => pages * p.Assumption("tokensPerPage", 1500) / 1e6 * f,
            "tokens-out-docs" => pages * p.Assumption("outputTokensPerPage", 300) / 1e6 * f,
            "pages" => (model == "per-1000-pages" ? pages / 1000 : pages) * f,
            "images" => (model == "per-1000-images" ? s.ImagesPerDay * 30 / 1000.0 : s.ImagesPerDay * 30.0) * f,
            "hours" => HoursPerMonth * f,
            "hours-ha" => HoursPerMonth * f * (s.IsRedundant ? 2 : 1),
            "iot-devices" => devices * f,
            "iot-msgs" => (model == "per-million-messages" ? msgsPerMonth / 1e6 : msgsPerMonth) * MessageMultiplier(s, p) * f,
            "iot-conn-minutes" => s.TotalIotDevices * 43_200.0 / 1e6 * f,
            "iot-hub-units" => s.TotalIotDevices == 0 ? 0 : Math.Ceiling(msgsPerDay * MessageMultiplier(s, p) / Math.Max(1, f > 1 ? f : 400_000)),
            "iot-gateways" => s.TotalIotDevices == 0 ? 0 : Math.Ceiling(s.TotalIotDevices / Math.Max(1, f > 1 ? f : 50)),
            "sims" => s.TotalIotDevices * f,
            "storage-gb" => f + pages * 0.15 / 1024 * 12 + msgsPerMonth * s.IotMessageBytes / 1024.0 / 1024 / 1024 * 12,
            "gpu-hours" => Math.Max(s.GpuNodes, s.LlmTier == "ローカル" ? 1 : 0) * HoursPerMonth * f,
            "sites" => s.ActiveSites * f,
            "warehouses" => s.Warehouses * f,
            "factories" => s.Factories * f,
            "showrooms" => s.Showrooms * f,
            "offices" => s.Offices * f,
            "houses" => s.AnnualHouses * f,
            "ops-fte" => s.OpsFte * f,
            _ => f,
        };
        return Math.Round(q, 4);
    }

    /// <summary>IoT のメッセージ課金単位 (Azure IoT Hub は 4 KB、AWS IoT Core は 5 KB) を超える大きさのメッセージは複数通として数える。</summary>
    private static double MessageMultiplier(Scenario s, PatternDef p)
    {
        var unit = p.Assumption("messageUnitBytes", 4096);
        return Math.Max(1, Math.Ceiling(s.IotMessageBytes / unit));
    }
}
