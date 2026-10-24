using System.Globalization;
using System.Net;
using System.Text;
using LumberAiSim.Core.Diagram;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Simulation;

namespace LumberAiSim.Core.Report;

/// <summary>
/// 構築例 1 件分の報告書 (HTML 1 ファイル)。前提、構成図 (SVG 埋め込み)、構成要素と経路、費用 (部品表と単価の出典)、
/// 導入工程、効果試算、セキュリティ対策、リスク、関係する規制、先行企業事例 (公開情報)、IoT 機器候補、構築手順、出典。
/// 外部リンクはすべて新しいタブで開く。
/// </summary>
public static class HtmlReport
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Link(string url, string? text = null) =>
        url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? $"<a href=\"{E(url)}\" target=\"_blank\" rel=\"noopener\">{E(text ?? url)}</a>"
            : E(text ?? url);

    private static string Yen(double v) => SimulationResult.Yen(v);

    public static string Write(SimulationResult r, Definition def, FactStatusBook? facts = null, string operatorName = "")
    {
        var scene = ArchitectureLayout.Build(r, def);
        var svg = SvgWriter.Write(scene);
        var s = r.Input;
        var usedFacts = new List<string>();
        string Ref(string? id)
        {
            if (id is null || def.Fact(id) is null) return "";
            if (!usedFacts.Contains(id)) usedFacts.Add(id);
            var warn = facts is not null && facts.NeedsReview(id) ? " <span class=\"warn\">要確認</span>" : "";
            return $" <a class=\"ref\" href=\"#{E(id)}\">[{E(id)}]</a>{warn}";
        }

        var sb = new StringBuilder();
        sb.Append("<!doctype html>\n<html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>{E(s.Name)} 構築例</title><style>{Css}</style></head><body>\n");
        sb.Append($"<header><h1>{E(s.Name)}</h1><p class=\"meta\">構築例 (シミュレーション) ・ {E(s.Cloud)} ・ LLM {E(s.LlmTier)} ・ 定義 v{r.DefinitionVersion} (出典確認 {E(def.CapturedAt)}) ・ 作成 {r.At.ToLocalTime():yyyy-MM-dd HH:mm} {E(operatorName)}</p>"
                  + "<p class=\"note\">費用は公表価格 (定義の既定単価、または手動ダウンロードした価格表) と入力した規模から機械的に計算した試算で、見積ではない。効果は前提を明示した試算で、断定ではない。</p></header>\n");
        sb.Append("<nav><b>目次</b> <a href=\"#s1\">前提</a> <a href=\"#s2\">構成図</a> <a href=\"#s3\">構成要素と経路</a> <a href=\"#s4\">費用</a> <a href=\"#s5\">導入工程</a> <a href=\"#s6\">効果試算</a> <a href=\"#s7\">セキュリティ対策</a> <a href=\"#s8\">リスク</a> <a href=\"#s9\">規制・制度</a> <a href=\"#s10\">先行企業事例</a> <a href=\"#s11\">IoT 機器候補</a> <a href=\"#s12\">構築手順</a> <a href=\"#s13\">出典</a></nav>\n");

        // 1. 前提
        sb.Append("<section id=\"s1\"><h2>1. 前提 (入力)</h2><table class=\"kv\">");
        void Kv(string k, string v) => sb.Append($"<tr><th>{E(k)}</th><td>{E(v)}</td></tr>");
        Kv("従業員数", $"{s.Employees:#,0} 人");
        Kv("年間引渡戸数", $"{s.AnnualHouses:#,0} 戸");
        Kv("建材流通の年間売上", $"{s.MaterialSalesBillionJpy:#,0} 億円");
        Kv("拠点", $"営業所 {s.Offices} ・ 展示場 {s.Showrooms} ・ 物流センター {s.Warehouses} ・ 工場 {s.Factories} ・ 同時進行現場 {s.ActiveSites:#,0}");
        Kv("既存 IT", $"基幹 {s.CoreSystem} ・ CRM {s.Crm} ・ Microsoft 365 {s.M365Plan} ・ 既存クラウド {s.ExistingCloud}");
        Kv("構築先", $"{s.Cloud} ・ LLM の水準 {s.LlmTier} ・ 可用性 {s.Availability} ・ データ所在 {(s.ResidencyJapan ? "日本国内" : "指定なし")} ・ オンプレ接続 {s.HybridLink}");
        Kv("規模", $"AI 利用者 {s.Users:#,0} 人 × {s.QueriesPerUserPerDay} 問/日 ・ 文書 {s.DocumentsPerMonth:#,0} 件/月 × {s.PagesPerDoc} 頁 ・ 画像 {s.ImagesPerDay:#,0} 枚/日 ・ GPU {s.GpuNodes} ノード ・ 運用 {s.OpsFte} FTE");
        Kv("IoT", s.TotalIotDevices == 0 ? "使わない" : $"{s.TotalIotDevices:#,0} 台 ({string.Join("、", s.IotDevices.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value:#,0}"))}) ・ {s.IotIntervalSec} 秒間隔 ・ {s.IotMessageBytes} バイト/通");
        Kv("為替・単価", $"1 USD = {r.FxUsdJpy:0.##} JPY ({r.FxSource}) ・ 人月 {Yen(r.PersonMonthJpy)} ・ 時間あたり人件費 {Yen(r.HourlyCostJpy)}");
        Kv("選んだパターン", string.Join(" / ", r.Patterns.Select(p => $"{p.Name} ({p.Cloud})")));
        if (s.Note.Length > 0) Kv("メモ", s.Note);
        sb.Append("</table>");
        if (r.Notes.Count > 0) sb.Append("<ul class=\"notes\">" + string.Concat(r.Notes.Select(n => $"<li>{E(n)}</li>")) + "</ul>");
        sb.Append("</section>\n");

        // 2. 構成図
        sb.Append($"<section id=\"s2\"><h2>2. 構成図</h2><div class=\"svg\">{svg}</div></section>\n");

        // 3. 構成要素と経路
        sb.Append("<section id=\"s3\"><h2>3. 構成要素と経路</h2>");
        foreach (var p in r.Patterns)
        {
            sb.Append($"<h3>{E(p.Name)} <small>({E(p.Cloud)} ・ {E(p.VariantName)})</small></h3><p>{E(p.Summary)}</p>");
            sb.Append("<table><tr><th>層</th><th>区域</th><th>箇所</th><th>入ってくる通信</th><th>ここで起きること</th><th>部品</th><th>セキュリティ</th></tr>");
            foreach (var h in p.Hops)
            {
                var comps = h.ComponentRefs.Select(c => def.Component(c)?.Name ?? c);
                sb.Append($"<tr><td>{E(h.Layer)}</td><td>{E(h.Zone)}</td><td><b>{E(h.Name)}</b><br><small>{E(Palette.KindName(h.Kind))}</small></td><td>{E(h.Protocol)}</td><td>{E(h.Detail)}</td><td>{string.Join("<br>", comps.Select(E))}</td><td>{string.Join("<br>", h.Security.Select(E))}</td></tr>");
            }
            sb.Append("</table>");
        }
        sb.Append("</section>\n");

        // 4. 費用
        sb.Append("<section id=\"s4\"><h2>4. 費用 (試算)</h2>");
        sb.Append("<table class=\"kv\">");
        Kv("月額 (クラウド・SaaS・回線・運用人員)", Yen(r.MonthlyJpy));
        Kv("年額", Yen(r.AnnualJpy));
        Kv("初期費用 (機器・一時費用)", Yen(r.InitialJpy));
        Kv("導入工程の人件費", $"{Yen(r.ImplementationJpy)} ({r.Phases.Sum(p => p.PersonMonths):0.#} 人月 × {Yen(r.PersonMonthJpy)})");
        Kv("初年度合計", Yen(r.FirstYearJpy));
        Kv("3 年合計", Yen(r.ThreeYearJpy));
        sb.Append("</table>");
        sb.Append("<table><tr><th>層</th><th>部品</th><th>クラウド</th><th>数量</th><th>単位</th><th>単価</th><th>月額 (円)</th><th>初期 (円)</th><th>数量の決め方</th><th>単価の出所</th></tr>");
        foreach (var l in r.Lines)
        {
            var unit = l.Currency == "JPY" ? $"¥{l.UnitPrice.ToString("#,0.####", CultureInfo.InvariantCulture)}" : $"{l.Currency} {l.UnitPrice.ToString("#,0.######", CultureInfo.InvariantCulture)} (≈¥{l.UnitPriceJpy.ToString("#,0.##", CultureInfo.InvariantCulture)})";
            sb.Append($"<tr><td>{E(l.Layer)}</td><td><b>{E(l.Name)}</b>{(l.Note.Length > 0 ? $"<br><small>{E(l.Note)}</small>" : "")}</td><td>{E(l.Cloud)}</td><td class=\"num\">{E(l.QtyText)}</td><td>{E(l.Unit)}</td><td>{E(unit)}</td>"
                      + $"<td class=\"num\">{(l.IsQuote ? "要見積" : Yen(l.MonthlyJpy))}</td><td class=\"num\">{(l.InitialJpy > 0 ? Yen(l.InitialJpy) : "")}</td><td><small>{E(l.QtyRule)}</small></td><td><small class=\"{(l.FromDownload ? "dl" : "")}\">{E(l.PriceSource)}</small>{(def.Component(l.ComponentId)?.Pricing.FactRef is { } fr ? Ref(fr) : "")}</td></tr>");
        }
        sb.Append($"<tr class=\"total\"><td colspan=\"6\">合計</td><td class=\"num\">{Yen(r.MonthlyJpy)}</td><td class=\"num\">{Yen(r.InitialJpy)}</td><td colspan=\"2\"></td></tr></table>");
        sb.Append("<p class=\"small\">単価の出所が「価格表 …」の行は手動ダウンロードした Azure 小売価格 API / AWS Price List の最新値、「定義の既定単価」の行は事前調査 (2026-10) の公表価格。USD は上記の為替で円換算。</p></section>\n");

        // 5. 導入工程
        sb.Append("<section id=\"s5\"><h2>5. 導入工程と体制</h2>");
        sb.Append($"<p>全体 {r.ImplementationMonths:0.#} か月 (フェーズを順に進めた場合) ・ {r.Phases.Sum(p => p.PersonMonths):0.#} 人月 ・ {Yen(r.ImplementationJpy)}</p>");
        sb.Append("<table><tr><th>フェーズ</th><th>期間 (月)</th><th>人月</th><th>費用 (円)</th><th>役割 (FTE)</th><th>成果物</th></tr>");
        foreach (var p in r.Phases)
            sb.Append($"<tr><td><b>{E(p.Name)}</b></td><td class=\"num\">{p.Months:0.#}</td><td class=\"num\">{p.PersonMonths:0.#}</td><td class=\"num\">{Yen(p.CostJpy)}</td><td>{string.Join("<br>", p.Roles.Select(E))}</td><td>{string.Join("<br>", p.Deliverables.Select(E))}</td></tr>");
        sb.Append("</table></section>\n");

        // 6. 効果試算
        sb.Append("<section id=\"s6\"><h2>6. 効果試算 (前提を明示した試算)</h2><table class=\"kv\">");
        Kv("前提", $"利用者 {s.Users:#,0} 人 × 1 人 1 月の削減時間 {(s.Users == 0 ? 0 : r.HoursSavedPerMonth / s.Users):0.#} 時間 × 時間あたり人件費 {Yen(r.HourlyCostJpy)}");
        Kv("削減時間 / 月", $"{r.HoursSavedPerMonth:#,0} 時間");
        Kv("金額換算 / 月", Yen(r.BenefitJpyPerMonth));
        Kv("月額費用との差", Yen(r.BenefitJpyPerMonth - r.MonthlyJpy));
        Kv("投資回収 (初期 + 導入工程)", r.PaybackMonths is { } pb ? $"{pb:0.#} か月" : "月額費用が金額換算の効果を上回るため回収できない (前提を見直す)");
        sb.Append("</table><p class=\"small\">削減時間の既定値はパターンごとに置いた目安 (先行企業の公表値・公開調査を参考にした仮定) で、自社の実測に置き換える前提。</p></section>\n");

        // 7. セキュリティ対策
        sb.Append("<section id=\"s7\"><h2>7. セキュリティ対策</h2>");
        foreach (var g in r.Controls.GroupBy(c => c.Layer))
        {
            sb.Append($"<h3>{E(g.Key)}</h3><table><tr><th>水準</th><th>対策</th><th>内容</th></tr>");
            foreach (var c in g)
                sb.Append($"<tr><td class=\"{(c.Level == "必須" ? "must" : c.Level == "推奨" ? "should" : "")}\">{E(c.Level)}</td><td><b>{E(c.Title)}</b></td><td>{E(c.Detail)}{Ref(c.FactRef)}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</section>\n");

        // 8. リスク
        sb.Append("<section id=\"s8\"><h2>8. リスクと手当て</h2><table><tr><th>リスク</th><th>手当て</th></tr>");
        foreach (var k in r.Risks) sb.Append($"<tr><td>{E(k.Risk)}</td><td>{E(k.Mitigation)}</td></tr>");
        foreach (var l in def.Lessons.Take(8)) sb.Append($"<tr><td>教訓: {E(l.Company)} ({E(l.Year)}) {E(l.What)}</td><td>{E(l.Lesson)}{Ref(l.FactRef)}</td></tr>");
        sb.Append("</table></section>\n");

        // 9. 規制
        var today = DateOnly.FromDateTime(r.At.LocalDateTime);
        sb.Append("<section id=\"s9\"><h2>9. 関係する規制・制度</h2><table><tr><th>名称</th><th>区分</th><th>状況</th><th>次の期日</th><th>設計・運用への含意</th></tr>");
        foreach (var g in r.RegulationIds.Select(id => def.Regulations.FirstOrDefault(x => x.Id == id)).Where(x => x is not null))
        {
            var nd = g!.NextDate(today);
            sb.Append($"<tr><td><b>{(g.Url.Length > 0 ? Link(g.Url, g.Name) : E(g.Name))}</b><br><small>{E(g.Jurisdiction)}</small></td><td>{E(g.Area)}</td><td>{E(g.Status)}</td><td>{(nd is null ? "" : E(nd.Date) + " " + E(nd.Event))}</td><td>{E(g.Implication)}{string.Concat(g.FactRefs.Select(Ref))}</td></tr>");
        }
        sb.Append("</table></section>\n");

        // 10. 事例
        sb.Append("<section id=\"s10\"><h2>10. 先行企業事例 (公開情報)</h2><table><tr><th>企業</th><th>国</th><th>用途</th><th>内容</th><th>効果 (公表)</th><th>確からしさ</th></tr>");
        foreach (var c in r.CaseIds.Select(id => def.Cases.FirstOrDefault(x => x.Id == id)).Where(x => x is not null))
            sb.Append($"<tr><td><b>{E(c!.Company)}</b><br><small>{E(c.Year)}</small></td><td>{E(c.Country)}</td><td>{E(c.UseCase)}{(c.Iot ? " (IoT)" : "")}</td><td>{E(c.Title)}<br><small>{E(c.Summary)}</small></td><td>{E(c.Outcome)}</td><td>{E(c.Confidence)} ・ {E(c.SourceType)}{Ref(c.FactRef)}</td></tr>");
        sb.Append("</table></section>\n");

        // 11. IoT 機器
        sb.Append("<section id=\"s11\"><h2>11. IoT 機器の候補 (具体的な製品名)</h2>");
        var devs = r.IotDeviceIds.Select(id => def.IotDevices.FirstOrDefault(x => x.Id == id)).Where(x => x is not null).ToList();
        if (devs.Count == 0) sb.Append("<p>この構築例は IoT 機器を使わない。</p>");
        else
        {
            sb.Append("<table><tr><th>カテゴリ</th><th>製品</th><th>メーカー</th><th>測るもの</th><th>通信</th><th>電源</th><th>クラウド連携</th><th>価格</th><th>国内入手</th></tr>");
            foreach (var d in devs)
                sb.Append($"<tr><td>{E(d!.Category)}</td><td><b>{(d.Url.Length > 0 ? Link(d.Url, d.Name) : E(d.Name))}</b></td><td>{E(d.Vendor)}</td><td>{E(d.Measures)}</td><td>{E(string.Join("/", d.Connectivity))}</td><td>{E(d.Power)}</td><td>{E(d.CloudIntegration)}</td><td>{E(d.Price)}</td><td>{E(d.AvailabilityJapan)}{Ref(d.FactRef)}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</section>\n");

        // 12. 構築手順
        sb.Append("<section id=\"s12\"><h2>12. 構築手順</h2>");
        foreach (var p in r.Patterns.Where(p => p.BuildSteps.Count > 0))
        {
            sb.Append($"<h3>{E(p.Name)} ({E(p.Cloud)})</h3><ol class=\"steps\">");
            foreach (var st in p.BuildSteps.OrderBy(x => x.No))
            {
                sb.Append($"<li><b>{E(st.Title)}</b> — {E(st.Detail)}");
                if (st.Console.Length > 0) sb.Append($"<br><small>操作: {E(st.Console)}</small>");
                if (st.Cli.Length > 0) sb.Append($"<pre>{E(st.Cli)}</pre>");
                if (st.Security.Length > 0) sb.Append($"<br><small class=\"sec\">セキュリティ: {E(st.Security)}</small>");
                sb.Append(Ref(st.FactRef)).Append("</li>");
            }
            sb.Append("</ol>");
        }
        sb.Append("</section>\n");

        // 13. 出典
        sb.Append("<section id=\"s13\"><h2>13. 出典</h2><ol class=\"refs\">");
        foreach (var id in usedFacts)
        {
            var f = def.Fact(id)!;
            sb.Append($"<li id=\"{E(id)}\">[{E(id)}] {E(f.Ja)} — {Link(f.Url)}{(f.Date.Length > 0 ? $" ({E(f.Date)})" : "")}<br><small class=\"anchor\">“{E(f.Anchor)}”{(f.Kind == "pdf" ? " (PDF)" : "")}</small></li>");
        }
        sb.Append("</ol><p class=\"small\">出典の一節は、情報源の手動更新で取り直したページに今も載っているかを確かめられる (載っていなければ「要確認」)。</p></section>\n");
        sb.Append($"<footer>木材建材・住宅 AI 構築シミュレーター ・ 定義 v{r.DefinitionVersion} ・ {r.At.ToLocalTime():yyyy-MM-dd HH:mm}</footer></body></html>");
        return sb.ToString();
    }

    private const string Css = """
        body{font-family:'Yu Gothic UI','Meiryo UI','Segoe UI',sans-serif;color:#1f2933;margin:0;background:#fff}
        header{background:#1e5aa8;color:#fff;padding:18px 28px}header h1{margin:0;font-size:22px}.meta{margin:6px 0 0;opacity:.9}.note{margin:8px 0 0;font-size:12.5px;opacity:.95}
        nav{padding:10px 28px;background:#eef2f7;font-size:13px}nav a{margin-right:10px;color:#1e5aa8;text-decoration:none}
        section{padding:14px 28px}h2{font-size:17px;border-left:5px solid #1e5aa8;padding-left:10px;margin:14px 0 10px}h3{font-size:14.5px;margin:14px 0 6px;color:#2f4f9a}
        table{border-collapse:collapse;width:100%;font-size:12.5px;margin:6px 0}th,td{border:1px solid #d9dee5;padding:5px 8px;vertical-align:top;text-align:left}th{background:#f3f5f8}
        td.num{text-align:right;white-space:nowrap}tr.total td{font-weight:bold;background:#fff8ea}table.kv th{width:240px;background:#f7f8fa}
        .svg svg{max-width:100%;height:auto;border:1px solid #e3e6ea}.must{color:#a61b1b;font-weight:bold}.should{color:#8a4b00}.warn{color:#a61b1b;font-weight:bold}
        .ref{color:#52606d;text-decoration:none;font-size:11px}.small{font-size:12px;color:#52606d}.notes li{color:#8a4b00}.dl{color:#1d6b36}
        pre{background:#f3f5f8;padding:6px 8px;border-radius:4px;font-size:12px;white-space:pre-wrap}ol.steps li{margin:6px 0}.sec{color:#1d6b36}
        ol.refs li{margin:4px 0;font-size:12.5px}.anchor{color:#52606d}footer{padding:14px 28px;color:#52606d;font-size:12px;border-top:1px solid #e3e6ea}
        @media print{nav{display:none}section{page-break-inside:avoid}}
        """;
}
