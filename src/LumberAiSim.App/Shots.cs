using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using LumberAiSim.App.Controls;
using LumberAiSim.App.Tabs;
using LumberAiSim.Core.Diagram;
using LumberAiSim.Core.Report;
using LumberAiSim.Core.Simulation;

namespace LumberAiSim.App;

/// <summary>
/// 説明書用の画面を保存する (--shots &lt;フォルダ&gt;)。全タブの画面 (PrintWindow でウィンドウ自身に描かせる) と、
/// 見本の構築例 (図 PNG・SVG と報告書 HTML) を書き出す。ネットワークと SQL Server には触らない。
/// </summary>
public static partial class Shots
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    public static int Run(AppState state, string dir, Stopwatch since)
    {
        Directory.CreateDirectory(dir);
        var n = 0;
        // 見本の構築例: 先頭 3 パターン (IoT を含むものを 1 つ入れる)
        var def = state.Definition;
        var picks = def.Patterns.Take(2).Select(p => p.Id).ToList();
        var iot = def.Patterns.FirstOrDefault(p => p.Iot && !picks.Contains(p.Id));
        if (iot is not null) picks.Add(iot.Id);
        state.Scenario.Name = "見本: 住宅営業 RAG + 見積 AI + 現場 IoT";
        state.Scenario.PatternIds = picks;
        foreach (var cat in def.Patterns.Where(p => picks.Contains(p.Id)).SelectMany(p => p.IotDeviceCategories).Distinct())
            state.Scenario.IotDevices[cat] = 300;
        state.Scenario.HybridLink = "専用線 100Mbps";
        var book = PriceBook.Default(state.Settings.DefaultUsdJpy, state.Settings.PersonMonthJpy, state.Settings.HourlyCostJpy);
        state.LastResult = Simulator.Run(state.Scenario, def, book);

        using var form = new MainForm(state, since) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), Width = 1500, Height = 950 };
        form.Show();
        Pump();
        for (var i = 0; i < form.Tabs.TabPages.Count; i++)
        {
            Console.WriteLine($"tab {i + 1}: {form.Tabs.TabPages[i].Text}");
            form.Tabs.SelectedIndex = i;
            form.Ensure(form.Tabs.SelectedTab);
            Pump();
            if (form.Tabs.SelectedTab?.Controls.Count > 0 && form.Tabs.SelectedTab.Controls[0] is SimulationTab sim)
            {
                sim.ShowResult(state.LastResult!, "見本 (既定単価)");
                Pump();
            }
            Capture(form, Path.Combine(dir, $"tab{i + 1:00}.png"));
            n++;
            // タブの中の小タブ (サブ画面) も 1 枚ずつ保存する
            var inner = Descendants(form.Tabs.SelectedTab!).OfType<TabControl>().ToList();
            for (var t = 0; t < inner.Count; t++)
            {
                for (var k = 1; k < inner[t].TabPages.Count; k++)
                {
                    inner[t].SelectedIndex = k;
                    Pump();
                    // 読み取り専用の文字欄はタブ切り替えで全文選択になるので、選択を外してから撮る
                    foreach (var tb in Descendants(inner[t].SelectedTab!).OfType<TextBox>()) tb.Select(0, 0);
                    form.Tabs.Focus();
                    Pump();
                    Capture(form, Path.Combine(dir, $"tab{i + 1:00}_{t + 1}_{k + 1:00}.png"));
                    n++;
                }
                inner[t].SelectedIndex = 0;
            }
        }
        form.Close();

        var sample = Path.Combine(dir, "sample");
        Directory.CreateDirectory(sample);
        var scene = ArchitectureLayout.Build(state.LastResult!, def);
        using (var bmp = GdiRenderer.ToBitmap(scene)) bmp.Save(Path.Combine(sample, "構成図.png"), ImageFormat.Png);
        File.WriteAllText(Path.Combine(sample, "構成図.svg"), SvgWriter.Write(scene), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(sample, "構築例報告書.html"), HtmlReport.Write(state.LastResult!, def, state.Facts, state.Operator), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(sample, "scenario.json"), state.Scenario.ToJson(), new UTF8Encoding(false));
        Console.WriteLine($"saved {n} screenshots + sample to {dir}");
        return 0;
    }

    private static IEnumerable<Control> Descendants(Control c)
    {
        foreach (Control x in c.Controls)
        {
            yield return x;
            foreach (var y in Descendants(x)) yield return y;
        }
    }

    private static void Pump()
    {
        for (var k = 0; k < 20; k++)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
    }

    private static void Capture(Form form, string path)
    {
        using var bmp = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            PrintWindow(form.Handle, hdc, 2);
            g.ReleaseHdc(hdc);
        }
        bmp.Save(path, ImageFormat.Png);
    }
}
