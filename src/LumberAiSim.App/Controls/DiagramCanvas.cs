using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using LumberAiSim.Core.Diagram;

namespace LumberAiSim.App.Controls;

/// <summary>図の部品 (DiagramScene) を GDI+ で描く。SVG 出力と同じ部品を描くので見た目がそろう。</summary>
public static class GdiRenderer
{
    private static readonly Dictionary<(float, bool), Font> Fonts = [];

    private static Font FontOf(float size, bool bold)
    {
        if (!Fonts.TryGetValue((size, bold), out var f))
        {
            f = new Font("Yu Gothic UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            Fonts[(size, bold)] = f;
        }
        return f;
    }

    public static Color C(string hex) => ColorTranslator.FromHtml(hex);

    public static void Draw(Graphics g, DiagramScene scene)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PageUnit = GraphicsUnit.Pixel;
        foreach (var s in scene.Shapes)
        {
            switch (s)
            {
                case BoxShape b:
                {
                    using var path = Rounded(b.X, b.Y, b.W, b.H, b.Radius);
                    using (var br = new SolidBrush(C(b.Fill))) g.FillPath(br, path);
                    if (b.StrokeWidth > 0)
                    {
                        using var pen = new Pen(C(b.Stroke), b.StrokeWidth);
                        if (b.Dashed) pen.DashPattern = [6f / b.StrokeWidth, 4f / b.StrokeWidth];
                        g.DrawPath(pen, path);
                    }
                    break;
                }
                case TextShape t:
                {
                    using var br = new SolidBrush(C(t.Color));
                    var f = FontOf(t.Size, t.Bold);
                    var sf = new StringFormat(StringFormat.GenericTypographic)
                    {
                        Alignment = t.Align switch { "center" => StringAlignment.Center, "right" => StringAlignment.Far, _ => StringAlignment.Near },
                        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
                    };
                    g.DrawString(t.Text, f, br, t.X, t.Y, sf);
                    break;
                }
                case LineShape l:
                {
                    using var pen = new Pen(C(l.Color), l.Width);
                    if (l.Dashed) pen.DashPattern = [5f / l.Width, 4f / l.Width];
                    if (l.Arrow) pen.CustomEndCap = new AdjustableArrowCap(4.5f, 5.5f, true);
                    g.DrawLine(pen, l.X1, l.Y1, l.X2, l.Y2);
                    break;
                }
                case ChipShape c:
                {
                    using var path = Rounded(c.X, c.Y, c.W, c.H, 4);
                    using (var br = new SolidBrush(C(c.Fill))) g.FillPath(br, path);
                    using var tb = new SolidBrush(C(c.Color));
                    var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
                    g.DrawString(c.Text, FontOf(10f, false), tb, new RectangleF(c.X + 6, c.Y + 3, c.W - 8, c.H - 3), sf);
                    break;
                }
            }
        }
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        if (r <= 0 || w <= 0 || h <= 0)
        {
            p.AddRectangle(new RectangleF(x, y, Math.Max(w, 0.1f), Math.Max(h, 0.1f)));
            return p;
        }
        var d = Math.Min(r * 2, Math.Min(w, h));
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>PNG 用の画像 (倍率 2 で描き、解像度 192 dpi を入れて Office に貼っても大きさが変わらないようにする)。</summary>
    public static Bitmap ToBitmap(DiagramScene scene, float scale = 2f)
    {
        var bmp = new Bitmap((int)Math.Ceiling(scene.Width * scale), (int)Math.Ceiling(scene.Height * scale), PixelFormat.Format32bppArgb);
        bmp.SetResolution(96 * scale, 96 * scale);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.ScaleTransform(scale, scale);
        Draw(g, scene);
        return bmp;
    }
}

/// <summary>図を表示する部品。クリックで箱を選べる。</summary>
public sealed class DiagramCanvas : Control
{
    private DiagramScene? _scene;
    private float _zoom = 1f;

    public DiagramCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        Cursor = Cursors.Hand;
    }

    public event Action<string?>? HopClicked;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DiagramScene? Scene
    {
        get => _scene;
        set
        {
            _scene = value;
            UpdateSize();
            Invalidate();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 0.4f, 2.5f);
            UpdateSize();
            Invalidate();
        }
    }

    private void UpdateSize()
    {
        if (_scene is null) return;
        var dpi = DeviceDpi / 96f;
        Size = new Size((int)(_scene.Width * _zoom * dpi) + 1, (int)(_scene.Height * _zoom * dpi) + 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.White);
        if (_scene is null) return;
        var s = _zoom * DeviceDpi / 96f;
        e.Graphics.ScaleTransform(s, s);
        GdiRenderer.Draw(e.Graphics, _scene);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_scene is null) return;
        var s = _zoom * DeviceDpi / 96f;
        HopClicked?.Invoke(_scene.HitTest(e.X / s, e.Y / s));
    }
}
