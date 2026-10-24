using LumberAiSim.Core.Official;

namespace LumberAiSim.App;

/// <summary>1 行 (または複数行) の入力を求める小窓。キャンセルなら null。</summary>
public static class Prompt
{
    public static string? Show(IWin32Window owner, string title, string label, string value, bool multiline = false)
    {
        using var f = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            Width = 640,
            Height = multiline ? 360 : 170,
            FormBorderStyle = FormBorderStyle.Sizable,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = Ui.Base,
        };
        var lb = new Label { Text = label, Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 8, 8, 0) };
        var tb = new TextBox { Text = value, Dock = DockStyle.Fill, Multiline = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 90 };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.AddRange([cancel, ok]);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 0) };
        body.Controls.Add(tb);
        f.Controls.Add(body);
        f.Controls.Add(lb);
        f.Controls.Add(bar);
        f.AcceptButton = multiline ? null : ok;
        f.CancelButton = cancel;
        return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
    }
}

/// <summary>複数の項目を一度に入力する小窓 (機器の手動登録・情報源の編集)。キャンセルなら null。</summary>
public static class FormDialog
{
    public static Dictionary<string, string>? Show(IWin32Window owner, string title, IReadOnlyList<(string Key, string Label, string Value, string[]? Choices)> fields)
    {
        using var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, Width = 720, Height = Math.Min(760, 120 + fields.Count * 34), Font = Ui.Base, MinimizeBox = false, MaximizeBox = false };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var inputs = new Dictionary<string, Control>();
        foreach (var (key, label, value, choices) in fields)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 8, 3) });
            Control c;
            if (choices is not null)
            {
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 420 };
                cb.Items.AddRange(choices);
                cb.Text = value;
                c = cb;
            }
            else c = new TextBox { Text = value, Width = 560 };
            inputs[key] = c;
            table.Controls.Add(c);
        }
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 90 };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.AddRange([cancel, ok]);
        f.Controls.Add(table);
        f.Controls.Add(bar);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return inputs.ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim());
    }
}

/// <summary>長い文字列を見せる窓 (コピーできる)。</summary>
public static class TextDialog
{
    public static void Show(IWin32Window owner, string title, string text, bool mono = false)
    {
        using var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, Width = 980, Height = 680, Font = Ui.Base };
        var tb = Ui.ReadOnlyText(mono);
        tb.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        tb.WordWrap = !mono;
        f.Controls.Add(tb);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.Add(new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, Width = 90 });
        bar.Controls.Add(Ui.Button("コピー", (_, _) => Clipboard.SetText(tb.Text)));
        f.Controls.Add(bar);
        f.ShowDialog(owner);
    }
}

/// <summary>2 つの本文の差分を色付きで見せる窓 (追加 = 緑、削除 = 赤)。</summary>
public static class DiffDialog
{
    public static void Show(IWin32Window owner, string title, string oldText, string newText)
    {
        var diff = LineDiff.Compute(oldText, newText);
        var (added, removed) = LineDiff.Count(diff);
        var hunks = LineDiff.Hunks(diff, 3);
        using var f = new Form { Text = $"{title} (追加 {added} 行・削除 {removed} 行)", StartPosition = FormStartPosition.CenterParent, Width = 1100, Height = 720, Font = Ui.Base };
        var rtb = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, Font = Ui.Mono, WordWrap = false, BackColor = Color.White };
        rtb.SuspendLayout();
        if (hunks.Count == 0) rtb.AppendText("違いはありません。");
        var shown = 0;
        foreach (var h in hunks)
        {
            if (++shown > 4000)
            {
                rtb.AppendText($"\n… 以降は省略 (全 {hunks.Count} 行)\n");
                break;
            }
            if (h is null)
            {
                rtb.SelectionColor = Color.Gray;
                rtb.AppendText("  ⋯\n");
                continue;
            }
            var (prefix, color, back) = h.Kind switch
            {
                DiffKind.Added => ("+ ", Color.FromArgb(20, 100, 40), Color.FromArgb(230, 246, 234)),
                DiffKind.Removed => ("- ", Color.FromArgb(160, 30, 30), Color.FromArgb(252, 232, 232)),
                _ => ("  ", Color.FromArgb(60, 60, 60), Color.White),
            };
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionColor = color;
            rtb.SelectionBackColor = back;
            var line = h.Text.Length > 400 ? h.Text[..400] + "…" : h.Text;
            rtb.AppendText(prefix + line + "\n");
        }
        rtb.ResumeLayout();
        f.Controls.Add(rtb);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.Add(new Button { Text = "閉じる", DialogResult = DialogResult.Cancel, Width = 90 });
        f.Controls.Add(bar);
        f.ShowDialog(owner);
    }
}
