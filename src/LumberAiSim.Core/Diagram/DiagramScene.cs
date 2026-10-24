using LumberAiSim.Core.Model;
using LumberAiSim.Core.Simulation;

namespace LumberAiSim.Core.Diagram;

/// <summary>図を構成する部品 (画面描画と SVG 出力で共通)。座標は論理ピクセル。</summary>
public abstract record Shape;

public sealed record BoxShape(float X, float Y, float W, float H, string Fill, string Stroke, float StrokeWidth, float Radius, bool Dashed = false, string? HopId = null) : Shape;

public sealed record TextShape(float X, float Y, string Text, float Size, string Color, bool Bold = false, string Align = "left") : Shape;

public sealed record LineShape(float X1, float Y1, float X2, float Y2, string Color, float Width, bool Dashed = false, bool Arrow = false) : Shape;

/// <summary>小さな札 (部品 = 青、セキュリティ = 緑、費用 = 橙、注意 = 赤)。</summary>
public sealed record ChipShape(float X, float Y, float W, float H, string Text, string Fill, string Color) : Shape;

public sealed class DiagramScene
{
    public float Width { get; set; }
    public float Height { get; set; }
    public List<Shape> Shapes { get; } = [];
    public string Title { get; set; } = "";

    /// <summary>クリックで箱を選ぶための当たり判定。</summary>
    public string? HitTest(float x, float y) =>
        Shapes.OfType<BoxShape>().LastOrDefault(b => b.HopId is not null && x >= b.X && x <= b.X + b.W && y >= b.Y && y <= b.Y + b.H)?.HopId;
}

public static class Palette
{
    public const string Ink = "#1f2933";
    public const string Muted = "#52606d";
    public const string Line = "#7b8794";
    public const string Accent = "#1e5aa8";
    public const string CompFill = "#e6edf7";
    public const string CompInk = "#1e5aa8";
    public const string SecFill = "#e3f4e8";
    public const string SecInk = "#1d6b36";
    public const string CostFill = "#fff1dc";
    public const string CostInk = "#8a4b00";
    public const string WarnFill = "#fde2e1";
    public const string WarnInk = "#a61b1b";
    public const string Selected = "#d97706";

    public static string ZoneFill(string zone) => zone switch
    {
        "社内" => "#eef2fb",
        "現場" => "#eef7ec",
        "住宅" => "#f3f0e6",
        "インターネット" => "#fdf6e9",
        "通信事業者網" => "#f3eefb",
        "AWS" => "#fff4e5",
        "Azure" => "#e8f3fc",
        "GCP" => "#e9f6f0",
        "オンプレ" => "#efeafb",
        "SaaS" => "#f0f4f4",
        _ => "#f4f6f8",
    };

    public static string ZoneInk(string zone) => zone switch
    {
        "AWS" => "#9a5b00",
        "Azure" => "#0f5a9c",
        "GCP" => "#0b6b3a",
        "オンプレ" => "#5b3fa0",
        "インターネット" => "#8a5a00",
        "通信事業者網" => "#5b3fa0",
        "社内" => "#2f4f9a",
        "現場" => "#2e6b2e",
        "住宅" => "#6b5a2e",
        "SaaS" => "#2f6b6b",
        _ => "#52606d",
    };

    public static string KindName(string kind) => kind switch
    {
        "user" => "利用者",
        "device" => "端末",
        "site-iot" => "IoT 機器",
        "gateway" => "ゲートウェイ",
        "connectivity" => "回線",
        "network" => "接続 (IaaS 連携)",
        "onprem" => "オンプレ・既存",
        "ingest" => "取込・連携",
        "data" => "データ基盤",
        "ai" => "AI",
        "app" => "アプリ",
        "identity" => "ID・認証",
        "security" => "セキュリティ",
        "monitor" => "監視・運用",
        "saas" => "SaaS",
        _ => kind,
    };
}

/// <summary>
/// 構築例の構成図。層 (利用者 → 端末・現場 → IoT・接続 → ネットワーク(IaaS連携) → 取込・連携 → データ基盤 → AI → アプリ・体験) を左から右へ列に並べ、
/// 列の中に選んだパターンの箱 (hop) を縦に積む。箱の中に部品の札 (青) と月額の札 (橙)、下にセキュリティの札 (緑)。
/// 統制・セキュリティと運用の層は上段に破線の箱で置く。背景の色は区域 (社内・現場・住宅・クラウド・オンプレ) で変える。
/// </summary>
public static class ArchitectureLayout
{
    public const float ColW = 196;
    public const float Gap = 58;
    public const float Margin = 24;
    public const float ChipH = 19;
    public const float BoxPad = 8;

    private static readonly string[] MainLayers = ["利用者", "端末・現場", "IoT・接続", "ネットワーク(IaaS連携)", "取込・連携", "データ基盤", "AI", "アプリ・体験"];
    private static readonly string[] SideLayers = ["統制・セキュリティ", "運用"];

    /// <summary>全角 1.0・半角 0.55 で幅を見積もる (SVG に自動折り返しが無いため自前で折る)。</summary>
    public static float TextWidth(string s, float size)
    {
        float w = 0;
        foreach (var ch in s) w += (ch < 0x2E80 ? 0.55f : 1.0f) * size;
        return w;
    }

    public static List<string> Wrap(string s, float size, float max, int maxLines = 3)
    {
        var lines = new List<string>();
        var cur = "";
        var cut = false;
        foreach (var ch in s)
        {
            if (TextWidth(cur + ch, size) > max && cur.Length > 0)
            {
                var sp = cur.LastIndexOf(' ');
                if (sp > cur.Length / 2 && ch != ' ')
                {
                    lines.Add(cur[..sp]);
                    cur = cur[(sp + 1)..];
                }
                else
                {
                    lines.Add(cur);
                    cur = "";
                }
                if (lines.Count == maxLines)
                {
                    cut = true;
                    break;
                }
            }
            if (cur.Length > 0 || ch != ' ') cur += ch;
        }
        if (!cut && cur.Length > 0) lines.Add(cur);
        if (cut && lines.Count > 0) lines[^1] = lines[^1].Length > 1 ? lines[^1][..^1] + "…" : lines[^1];
        return lines;
    }

    private sealed class Node
    {
        public string Id = "";
        public string Name = "";
        public string Kind = "";
        public string Layer = "";
        public string Zone = "";
        public string Protocol = "";
        public List<string> Components = [];
        public List<string> Security = [];
        public double MonthlyJpy;
        public List<string> Patterns = [];
    }

    public static DiagramScene Build(SimulationResult r, Definition def, string? selectedHop = null)
    {
        var scene = new DiagramScene { Title = r.Input.Name };
        var lineById = r.Lines.ToDictionary(l => l.ComponentId, l => l, StringComparer.Ordinal);

        // 箱 = hop を層と名前でまとめる (複数パターンで同じ箱は 1 つにする)
        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        var order = new List<Node>();
        foreach (var p in r.Patterns)
        {
            foreach (var h in p.Hops)
            {
                var key = $"{h.Layer}|{h.Name}";
                if (!nodes.TryGetValue(key, out var n))
                {
                    n = new Node { Id = $"{p.PatternId}:{h.Id}", Name = h.Name, Kind = h.Kind, Layer = h.Layer, Zone = h.Zone, Protocol = h.Protocol };
                    nodes[key] = n;
                    order.Add(n);
                }
                n.Patterns.Add(p.PatternId);
                foreach (var c in h.ComponentRefs)
                {
                    if (!lineById.TryGetValue(c, out var line)) continue;
                    if (n.Components.Contains(c)) continue;
                    n.Components.Add(c);
                    n.MonthlyJpy += line.MonthlyJpy;
                }
                foreach (var sec in h.Security) if (!n.Security.Contains(sec)) n.Security.Add(sec);
            }
        }

        var columns = MainLayers.Select(l => order.Where(n => n.Layer == l).ToList()).Where(c => c.Count > 0).ToList();
        // 統制・運用の箱はパターンをまたいで層ごとに 1 つにまとめる (部品と月額を合算)
        var side = new List<Node>();
        foreach (var layer in SideLayers)
        {
            var group = order.Where(n => n.Layer == layer).ToList();
            if (group.Count == 0) continue;
            var merged = new Node { Id = group[0].Id, Kind = group[0].Kind, Layer = layer, Zone = group[0].Zone, Protocol = "" };
            var names = group.Select(n => n.Name.Split(" ほか")[0]).Distinct().ToList();
            merged.Name = string.Join(" / ", names.Take(2)) + (names.Count > 2 ? $" ほか {names.Count - 2}" : "");
            foreach (var n in group)
            {
                merged.Patterns.AddRange(n.Patterns);
                foreach (var c in n.Components)
                {
                    if (merged.Components.Contains(c)) continue;
                    merged.Components.Add(c);
                    merged.MonthlyJpy += lineById[c].MonthlyJpy;
                }
                foreach (var sec in n.Security) if (!merged.Security.Contains(sec)) merged.Security.Add(sec);
            }
            side.Add(merged);
        }

        float NodeHeight(Node n)
        {
            var nameLines = Wrap(n.Name, 12.5f, ColW - 2 * BoxPad, 2).Count;
            var chips = Math.Min(n.Components.Count, 6) + (n.MonthlyJpy > 0 ? 1 : 0);
            return 30 + nameLines * 16 + chips * (ChipH + 3) + 8;
        }
        float NodeBlock(Node n) => NodeHeight(n) + Math.Min(n.Security.Count, 3) * (ChipH + 3) + 14;

        var titleH = 60f;
        var sideTop = Margin + titleH;
        var sideH = side.Count > 0 ? 64f : 0f;
        var mainTop = sideTop + sideH + (side.Count > 0 ? 34 : 10);
        var colHeights = columns.Select(c => c.Sum(NodeBlock) + 40).DefaultIfEmpty(120).ToList();
        var mainH = colHeights.Max();
        scene.Width = Math.Max(820, Margin * 2 + columns.Count * ColW + Math.Max(0, columns.Count - 1) * Gap);
        scene.Height = mainTop + mainH + 56;
        if (side.Count > 0)
        {
            var need = Margin * 2 + side.Count * (ColW * 0.9f + 16);
            scene.Width = Math.Max(scene.Width, need);
        }

        scene.Shapes.Add(new BoxShape(0, 0, scene.Width, scene.Height, "#ffffff", "#ffffff", 0, 0));
        scene.Shapes.Add(new TextShape(Margin, Margin + 2, r.Input.Name, 18, Palette.Ink, Bold: true));
        var sub = $"{r.Input.Cloud} ・ LLM {r.Input.LlmTier} ・ パターン {r.Patterns.Count} ・ 月額 {SimulationResult.Yen(r.MonthlyJpy)} ・ 初期 {SimulationResult.Yen(r.InitialJpy + r.ImplementationJpy)} (導入工程を含む) ・ 1 USD = {r.FxUsdJpy:0.##} JPY";
        scene.Shapes.Add(new TextShape(Margin, Margin + 30, sub, 11.5f, Palette.Muted));

        // 上段: 統制・セキュリティ・運用 (破線)
        var sideCenters = new List<(float X, float Y)>();
        if (side.Count > 0)
        {
            var sw = ColW * 0.9f;
            var total = side.Count * sw + (side.Count - 1) * 16;
            var sx = Math.Max(Margin, (scene.Width - total) / 2);
            for (var i = 0; i < side.Count; i++)
            {
                var n = side[i];
                var x = sx + i * (sw + 16);
                var sel = n.Id == selectedHop;
                scene.Shapes.Add(new BoxShape(x, sideTop, sw, sideH, "#fbfbfe", sel ? Palette.Selected : "#8e7cc3", sel ? 3 : 1.3f, 8, Dashed: true, HopId: n.Id));
                scene.Shapes.Add(new ChipShape(x + 8, sideTop + 6, TextWidth(n.Layer, 10) + 12, 16, n.Layer, "#efeafb", "#5b3fa0"));
                var lines = Wrap(n.Name, 12, sw - 16, 1);
                scene.Shapes.Add(new TextShape(x + 8, sideTop + 26, lines[0], 12, Palette.Ink, Bold: true));
                var comps = string.Join(" ・ ", n.Components.Select(c => lineById[c].Name));
                if (comps.Length > 0) scene.Shapes.Add(new TextShape(x + 8, sideTop + 44, Wrap(comps, 9.5f, sw - 16, 1)[0], 9.5f, Palette.Muted));
                sideCenters.Add((x + sw / 2, sideTop + sideH));
            }
        }

        // 主経路の列
        var colX = new List<float>();
        for (var ci = 0; ci < columns.Count; ci++)
        {
            var col = columns[ci];
            var x = Margin + ci * (ColW + Gap);
            colX.Add(x);
            var layer = col[0].Layer;
            scene.Shapes.Add(new BoxShape(x - 6, mainTop - 26, ColW + 12, mainH, "#f7f8fa", "#f7f8fa", 0, 10));
            scene.Shapes.Add(new TextShape(x + 2, mainTop - 22, layer, 11.5f, Palette.Muted, Bold: true));
            var y = mainTop + 6;
            foreach (var n in col)
            {
                var h = NodeHeight(n);
                var sel = n.Id == selectedHop;
                scene.Shapes.Add(new BoxShape(x, y, ColW, h, Palette.ZoneFill(n.Zone), sel ? Palette.Selected : Palette.ZoneInk(n.Zone), sel ? 3 : 1.4f, 8, HopId: n.Id));
                var kind = Palette.KindName(n.Kind);
                scene.Shapes.Add(new ChipShape(x + BoxPad, y + 6, TextWidth(kind, 10) + 12, 16, kind, "#ffffff", Palette.ZoneInk(n.Zone)));
                scene.Shapes.Add(new TextShape(x + ColW - BoxPad, y + 7, n.Zone, 9.5f, Palette.ZoneInk(n.Zone), Align: "right"));
                var nameLines = Wrap(n.Name, 12.5f, ColW - 2 * BoxPad, 2);
                var ty = y + 28;
                foreach (var l in nameLines)
                {
                    scene.Shapes.Add(new TextShape(x + BoxPad, ty, l, 12.5f, Palette.Ink, Bold: true));
                    ty += 16;
                }
                ty += 2;
                foreach (var c in n.Components.Take(6))
                {
                    var line = lineById[c];
                    var label = Wrap(line.Name, 10, ColW - 2 * BoxPad - 10, 1)[0];
                    scene.Shapes.Add(new ChipShape(x + BoxPad, ty, ColW - 2 * BoxPad, ChipH, label, Palette.CompFill, Palette.CompInk));
                    ty += ChipH + 3;
                }
                if (n.Components.Count > 6)
                {
                    scene.Shapes.Add(new TextShape(x + ColW - BoxPad, ty - 2, $"ほか {n.Components.Count - 6} 件", 9, Palette.Muted, Align: "right"));
                }
                if (n.MonthlyJpy > 0)
                {
                    scene.Shapes.Add(new ChipShape(x + BoxPad, ty, ColW - 2 * BoxPad, ChipH, $"月額 {SimulationResult.Yen(n.MonthlyJpy)}", Palette.CostFill, Palette.CostInk));
                    ty += ChipH + 3;
                }
                var sy = y + h + 4;
                foreach (var sec in n.Security.Take(3))
                {
                    scene.Shapes.Add(new ChipShape(x, sy, ColW, ChipH, Wrap(sec, 10, ColW - 12, 1)[0], Palette.SecFill, Palette.SecInk));
                    sy += ChipH + 3;
                }
                y += NodeBlock(n);
            }
            // 列の間の矢印 (次の列の最初の箱のプロトコルを添える)
            if (ci + 1 < columns.Count)
            {
                var ax1 = x + ColW + 3;
                var ax2 = x + ColW + Gap - 5;
                var ay = mainTop + 40;
                scene.Shapes.Add(new LineShape(ax1, ay, ax2, ay, Palette.Line, 2, Arrow: true));
                var proto = columns[ci + 1].Select(n => n.Protocol).FirstOrDefault(p => p.Length > 0) ?? "";
                if (proto.Length > 0)
                {
                    var lines = Wrap(proto, 9, Gap - 6, 3);
                    for (var k = 0; k < lines.Count; k++)
                        scene.Shapes.Add(new TextShape((ax1 + ax2) / 2, ay + 4 + k * 11, lines[k], 9, Palette.Muted, Align: "center"));
                }
            }
        }

        // 上段の箱から AI・アプリ列へ破線
        if (side.Count > 0 && columns.Count > 0)
        {
            var targetIdx = columns.FindIndex(c => c[0].Layer == "AI");
            if (targetIdx < 0) targetIdx = columns.Count - 1;
            var tx = colX[targetIdx] + ColW / 2;
            foreach (var (cx, cy) in sideCenters)
                scene.Shapes.Add(new LineShape(cx, cy, tx, mainTop - 28, "#8e7cc3", 1.2f, Dashed: true, Arrow: true));
        }

        scene.Shapes.Add(new TextShape(Margin, scene.Height - 28,
            "青の札 = 部品 (費用計算に入っているもの)　橙の札 = その箱の月額　緑の札 = セキュリティ対策　破線 = 統制・運用 (経路の外)　箱の色 = 区域 (社内・現場・住宅・クラウド・オンプレ)",
            10, Palette.Muted));
        return scene;
    }
}
