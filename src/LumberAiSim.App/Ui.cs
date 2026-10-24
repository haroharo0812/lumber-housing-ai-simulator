using System.Diagnostics;

namespace LumberAiSim.App;

/// <summary>画面部品を作る小さな道具。デザイナーは使わずコードで組む。</summary>
public static class Ui
{
    public static readonly Font Base = new("Yu Gothic UI", 9f);
    public static readonly Font Bold = new("Yu Gothic UI", 9f, FontStyle.Bold);
    public static readonly Font Title = new("Yu Gothic UI", 12f, FontStyle.Bold);
    public static readonly Font Big = new("Yu Gothic UI", 14f, FontStyle.Bold);
    public static readonly Font Mono = new("Consolas", 9.5f);

    public static readonly Color Brand = Color.FromArgb(30, 90, 168);
    public static readonly Color Ok = Color.FromArgb(29, 107, 54);
    public static readonly Color Ng = Color.FromArgb(166, 27, 27);
    public static readonly Color Cond = Color.FromArgb(138, 90, 0);
    public static readonly Color Muted = Color.FromArgb(82, 96, 109);
    public static readonly Color OkBack = Color.FromArgb(227, 244, 232);
    public static readonly Color NgBack = Color.FromArgb(253, 226, 225);
    public static readonly Color CondBack = Color.FromArgb(255, 244, 214);
    public static readonly Color NaBack = Color.FromArgb(240, 242, 245);
    public static readonly Color InfoBack = Color.FromArgb(230, 237, 247);

    public static ListView List(params (string Text, int Width)[] columns)
    {
        var lv = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false,
            Dock = DockStyle.Fill,
            Font = Base,
            ShowItemToolTips = true,
        };
        foreach (var (t, w) in columns) lv.Columns.Add(t, w);
        return lv;
    }

    public static Button Button(string text, EventHandler onClick, int width = 0)
    {
        var b = new Button { Text = text, AutoSize = width == 0, Height = 28, Margin = new Padding(3), Font = Base, UseVisualStyleBackColor = true };
        if (width > 0) b.Width = width;
        b.Click += onClick;
        return b;
    }

    public static FlowLayoutPanel Bar(params Control[] controls)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(4, 4, 4, 2) };
        p.Controls.AddRange(controls);
        return p;
    }

    public static Label Label(string text, bool bold = false) =>
        new() { Text = text, AutoSize = true, Font = bold ? Bold : Base, Margin = new Padding(6, 8, 3, 3) };

    public static Label Note(string text) =>
        new() { Text = text, AutoSize = true, Font = Base, ForeColor = Muted, Margin = new Padding(6, 8, 3, 3) };

    public static TextBox ReadOnlyText(bool mono = false) => new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Both,
        WordWrap = true,
        Dock = DockStyle.Fill,
        Font = mono ? Mono : Base,
        BackColor = SystemColors.Window,
    };

    public static ComboBox Combo(IEnumerable<string> items, int width = 160, string? selected = null)
    {
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Font = Base, Margin = new Padding(3, 5, 3, 3) };
        foreach (var i in items) cb.Items.Add(i);
        if (cb.Items.Count > 0) cb.SelectedIndex = Math.Max(0, selected is null ? 0 : cb.Items.IndexOf(selected));
        return cb;
    }

    public static NumericUpDown Number(decimal value, decimal min, decimal max, int decimals = 0, int width = 90, decimal increment = 1)
    {
        var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = decimals, Width = width, Font = Base, Margin = new Padding(3, 5, 3, 3), Increment = increment, ThousandsSeparator = true };
        n.Value = Math.Clamp(value, min, max);
        return n;
    }

    public static TextBox Text(string value, int width = 200) => new() { Text = value, Width = width, Font = Base, Margin = new Padding(3, 5, 3, 3) };

    public static SplitContainer Split(Orientation o, float ratio)
    {
        var s = new SplitContainer { Dock = DockStyle.Fill, Orientation = o, SplitterWidth = 6 };
        // 実寸が決まる前に SplitterDistance を入れると効かない (既定 150px で検証される) ため、初回の大きさ確定時に割合で入れる
        void Apply(object? sender, EventArgs e)
        {
            var total = o == Orientation.Vertical ? s.Width : s.Height;
            if (total < 80) return;
            s.SizeChanged -= Apply;
            try
            {
                s.SplitterDistance = Math.Clamp((int)(total * ratio), 25, total - 25);
            }
            catch (InvalidOperationException)
            {
            }
        }
        s.SizeChanged += Apply;
        return s;
    }

    /// <summary>見出し付きのグループ (縦に並べる入力欄の枝)。</summary>
    public static GroupBox Group(string title, Control inner)
    {
        var g = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, Font = Bold, Padding = new Padding(8, 4, 8, 8), Margin = new Padding(4) };
        inner.Dock = DockStyle.Fill;
        inner.Font = Base;
        g.Controls.Add(inner);
        return g;
    }

    /// <summary>ラベルと入力欄を 2 列に並べる表。</summary>
    public static TableLayoutPanel Form(params (string Label, Control Input)[] rows)
    {
        var t = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Padding = new Padding(2) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (label, input) in rows)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Font = Base, Margin = new Padding(3, 8, 6, 3) });
            input.Font = Base;
            t.Controls.Add(input);
        }
        return t;
    }

    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "開けませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public static void Error(IWin32Window? owner, string title, Exception ex) =>
        MessageBox.Show(owner, ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);

    public static void Info(IWin32Window? owner, string title, string text) =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static bool Confirm(IWin32Window? owner, string title, string text) =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    public static void AutoWidth(ListView lv, int lastMin = 200)
    {
        if (lv.Columns.Count == 0) return;
        var last = lv.Columns[^1];
        var used = lv.Columns.Cast<ColumnHeader>().Take(lv.Columns.Count - 1).Sum(c => c.Width);
        last.Width = Math.Max(lastMin, lv.ClientSize.Width - used - 4);
    }

    public static Color LevelBack(string level) => level switch
    {
        "必須" => NgBack,
        "推奨" => CondBack,
        _ => NaBack,
    };

    public static string Yen(double v) => Core.Simulation.SimulationResult.Yen(v);

    /// <summary>文字列を 1 行の説明に (改行を空白に)。</summary>
    public static string OneLine(string s, int max = 160)
    {
        var t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return t.Length > max ? t[..max] + "…" : t;
    }
}
