using System.Diagnostics;

namespace LumberAiSim.App;

internal static class Program
{
    /// <summary>
    /// 起動。引数:
    ///   (なし)                  通常起動
    ///   --shots &lt;フォルダ&gt;     全タブの画面と見本の構築例 (図・報告書) を保存して終了 (説明書用。ネットワーク・SQL Server は使わない)
    ///   --settings &lt;パス&gt;     別の設定ファイルで起動 (検証用)
    ///   --download file|sql|both [--group news|price|stat|reg|device|paper|model|page|all] [--only id,id]
    ///                           画面を開かずに手動ダウンロードする (結果は標準出力)
    ///   --simulate &lt;シナリオ JSON&gt; &lt;出力 HTML&gt;   画面を開かずに構築例を計算して報告書を書く
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var since = Stopwatch.StartNew();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(new Font("Yu Gothic UI", 9f));

        string? Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var state = new AppState(Arg("--settings"));
        if (Arg("--download") is { } target) return CommandLine.Download(state, target, Arg("--only"), Arg("--group"));
        if (Arg("--simulate") is { } scenarioPath)
        {
            var i = Array.IndexOf(args, "--simulate");
            return CommandLine.Simulate(state, scenarioPath, i + 2 < args.Length ? args[i + 2] : null);
        }
        if (Arg("--shots") is { } dir)
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            return Shots.Run(state, dir, since);
        }

        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "予期しないエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new MainForm(state, since));
        return 0;
    }
}
