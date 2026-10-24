using System.Globalization;
using System.Net;
using System.Text;

namespace LumberAiSim.Core.Diagram;

/// <summary>図を SVG にする (Word・Excel・ブラウザに貼れる)。</summary>
public static class SvgWriter
{
    private static string F(float v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string E(string s) => WebUtility.HtmlEncode(s);

    public static string Write(DiagramScene scene)
    {
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(scene.Width)}\" height=\"{F(scene.Height)}\" viewBox=\"0 0 {F(scene.Width)} {F(scene.Height)}\" ")
          .Append("font-family=\"'Yu Gothic UI','Meiryo UI','Segoe UI',sans-serif\">\n");
        sb.Append($"<title>{E(scene.Title)}</title>\n");
        sb.Append("<defs><marker id=\"arrow\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"7\" markerHeight=\"7\" orient=\"auto-start-reverse\">")
          .Append("<path d=\"M0,0 L10,5 L0,10 z\" fill=\"#7b8794\"/></marker></defs>\n");
        foreach (var s in scene.Shapes)
        {
            switch (s)
            {
                case BoxShape b:
                    sb.Append($"<rect x=\"{F(b.X)}\" y=\"{F(b.Y)}\" width=\"{F(b.W)}\" height=\"{F(b.H)}\" rx=\"{F(b.Radius)}\" fill=\"{b.Fill}\"");
                    if (b.StrokeWidth > 0) sb.Append($" stroke=\"{b.Stroke}\" stroke-width=\"{F(b.StrokeWidth)}\"");
                    if (b.Dashed) sb.Append(" stroke-dasharray=\"6 4\"");
                    sb.Append("/>\n");
                    break;
                case TextShape t:
                    var anchor = t.Align switch { "center" => "middle", "right" => "end", _ => "start" };
                    sb.Append($"<text x=\"{F(t.X)}\" y=\"{F(t.Y + t.Size)}\" font-size=\"{F(t.Size)}\" fill=\"{t.Color}\" text-anchor=\"{anchor}\"");
                    if (t.Bold) sb.Append(" font-weight=\"bold\"");
                    sb.Append($">{E(t.Text)}</text>\n");
                    break;
                case LineShape l:
                    sb.Append($"<line x1=\"{F(l.X1)}\" y1=\"{F(l.Y1)}\" x2=\"{F(l.X2)}\" y2=\"{F(l.Y2)}\" stroke=\"{l.Color}\" stroke-width=\"{F(l.Width)}\"");
                    if (l.Dashed) sb.Append(" stroke-dasharray=\"5 4\"");
                    if (l.Arrow) sb.Append(" marker-end=\"url(#arrow)\"");
                    sb.Append("/>\n");
                    break;
                case ChipShape c:
                    sb.Append($"<rect x=\"{F(c.X)}\" y=\"{F(c.Y)}\" width=\"{F(c.W)}\" height=\"{F(c.H)}\" rx=\"4\" fill=\"{c.Fill}\"/>\n");
                    sb.Append($"<text x=\"{F(c.X + 6)}\" y=\"{F(c.Y + c.H - 5.5f)}\" font-size=\"10\" fill=\"{c.Color}\">{E(c.Text)}</text>\n");
                    break;
            }
        }
        sb.Append("</svg>\n");
        return sb.ToString();
    }
}
