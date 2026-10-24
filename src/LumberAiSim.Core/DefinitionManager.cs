using System.Text;
using System.Text.Json;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core;

/// <summary>
/// 定義の版の管理。定義は「取り込み」「一節の更新」「情報源の編集」「元に戻す」の手動操作でだけ変わる。
/// 現在の定義は データフォルダ\definitions\current.json (無ければ埋め込みの版 1)。
/// 版を変えるたびに、ファイルの履歴へ必ず残し、SQL Server を使う設定なら SQL Server にも残す。
/// </summary>
public sealed class DefinitionManager(string dataRoot)
{
    public string CurrentPath => Path.Combine(dataRoot, "definitions", "current.json");

    /// <summary>読み込みで問題があったとき (current.json が壊れていて埋め込みの版で起動した等)。</summary>
    public string? LoadWarning { get; private set; }

    public bool UsingBundled { get; private set; }

    public Definition LoadCurrent()
    {
        LoadWarning = null;
        if (File.Exists(CurrentPath))
        {
            try
            {
                var d = Definition.Parse(File.ReadAllText(CurrentPath));
                var v = DefinitionValidator.Validate(d);
                if (v.Ok)
                {
                    UsingBundled = false;
                    return d;
                }
                LoadWarning = "取り込み済みの定義に誤りがあるため、埋め込みの定義で起動した: " + string.Join(" / ", v.Errors.Take(3));
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
            {
                LoadWarning = "取り込み済みの定義を読めないため、埋め込みの定義で起動した: " + ex.Message;
            }
        }
        UsingBundled = true;
        return Definition.Bundled();
    }

    public static string Sha256(string json) => Analyzer.Sha256(Encoding.UTF8.GetBytes(json));

    public sealed record ApplyResult(Definition Definition, DefinitionVersionRecord Record, List<string> StoreErrors, DefinitionDiff Diff);

    /// <summary>新しい定義を現在の定義にする。版は現在の版 + 1。検査で誤りがあれば例外にして何も変えない。</summary>
    public async Task<ApplyResult> ApplyAsync(Definition current, Definition next, string action, string reason, string operatorName,
        FileHistoryStore fileStore, IHistoryStore? sqlStore, CancellationToken ct = default)
    {
        var check = DefinitionValidator.Validate(next);
        if (!check.Ok) throw new InvalidDataException("定義に誤りがある:\n" + string.Join("\n", check.Errors.Take(20)));
        next = next.Clone();
        next.Version = current.Version + 1;
        if (string.IsNullOrWhiteSpace(next.Note) || next.Note == current.Note) next.Note = $"{action}: {reason}".Trim();

        var diff = DefinitionDiff.Compute(current, next);
        var errors = new List<string>();
        var stores = new List<IHistoryStore> { fileStore };
        if (sqlStore is not null) stores.Add(sqlStore);

        // 最初の変更のときは、元になった版も履歴に入れておく (いつでも戻せるように)
        foreach (var s in stores.ToList())
        {
            try
            {
                await s.EnsureReadyAsync(ct).ConfigureAwait(false);
                if ((await s.ListDefinitionVersionsAsync(ct).ConfigureAwait(false)).Count == 0)
                {
                    var baseJson = current.ToJson();
                    await s.SaveDefinitionVersionAsync(new DefinitionVersionRecord
                    {
                        Version = current.Version,
                        AppliedAt = DateTimeOffset.Now.AddMilliseconds(-1),
                        Operator = operatorName,
                        Action = "初期",
                        Reason = UsingBundled ? "埋め込みの定義 (事前調査)" : "取り込み済みの定義",
                        Summary = DefinitionDiff.Counts(current),
                        Sha256 = Sha256(baseJson),
                    }, baseJson, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && s.Kind == StoreKind.Sql)
            {
                errors.Add($"SQL Server: {ex.Message}");
                stores.Remove(s);
            }
        }

        var json = next.ToJson();
        Directory.CreateDirectory(Path.GetDirectoryName(CurrentPath)!);
        var tmp = CurrentPath + ".tmp";
        await File.WriteAllTextAsync(tmp, json, new UTF8Encoding(false), ct).ConfigureAwait(false);
        File.Move(tmp, CurrentPath, overwrite: true);
        UsingBundled = false;

        var summaryLines = diff.Lines().ToList();
        var record = new DefinitionVersionRecord
        {
            Version = next.Version,
            AppliedAt = DateTimeOffset.Now,
            Operator = operatorName,
            Action = action,
            Reason = reason,
            Summary = summaryLines.Count == 0 ? "内容の違いなし (版だけ更新)" : string.Join("\n", summaryLines),
            Sha256 = Sha256(json),
        };
        foreach (var s in stores)
        {
            var copy = s.Kind == StoreKind.File ? record : CloneRecord(record);
            try
            {
                await s.SaveDefinitionVersionAsync(copy, json, ct).ConfigureAwait(false);
                await s.LogAsync(new OperationRecord
                {
                    At = record.AppliedAt,
                    Operator = operatorName,
                    Machine = Environment.MachineName,
                    Action = "定義の更新",
                    Detail = $"v{current.Version}→v{next.Version} {action}: {reason}",
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && s.Kind == StoreKind.Sql)
            {
                errors.Add($"SQL Server: {ex.Message}");
            }
        }
        return new ApplyResult(next, record, errors, diff);
    }

    private static DefinitionVersionRecord CloneRecord(DefinitionVersionRecord r) => new()
    {
        Version = r.Version,
        AppliedAt = r.AppliedAt,
        Operator = r.Operator,
        Action = r.Action,
        Reason = r.Reason,
        Summary = r.Summary,
        Sha256 = r.Sha256,
    };
}

/// <summary>2 つの定義の違い (集合ごとの追加・削除・変更)。</summary>
public sealed class DefinitionDiff
{
    public sealed record Entry(string Collection, int Added, int Removed, int Changed, List<string> AddedIds, List<string> RemovedIds, List<string> ChangedIds);

    public List<Entry> Entries { get; } = [];

    public static DefinitionDiff Compute(Definition a, Definition b)
    {
        var d = new DefinitionDiff();
        d.Add("useCases", a.UseCases, b.UseCases, x => x.Id);
        d.Add("cases", a.Cases, b.Cases, x => x.Id);
        d.Add("technologies", a.Technologies, b.Technologies, x => x.Id);
        d.Add("iotDevices", a.IotDevices, b.IotDevices, x => x.Id);
        d.Add("regulations", a.Regulations, b.Regulations, x => x.Id);
        d.Add("stats", a.Stats, b.Stats, x => x.Id);
        d.Add("lessons", a.Lessons, b.Lessons, x => x.Id);
        d.Add("components", a.Components, b.Components, x => x.Id);
        d.Add("patterns", a.Patterns, b.Patterns, x => x.Id);
        d.Add("sources", a.Sources, b.Sources, x => x.Id);
        d.Add("facts", a.Facts, b.Facts, x => x.Id);
        return d;
    }

    private void Add<T>(string name, List<T> a, List<T> b, Func<T, string> id)
    {
        var ma = a.ToDictionary(id, x => JsonSerializer.Serialize(x, Definition.Json), StringComparer.Ordinal);
        var mb = b.ToDictionary(id, x => JsonSerializer.Serialize(x, Definition.Json), StringComparer.Ordinal);
        var added = mb.Keys.Where(k => !ma.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var removed = ma.Keys.Where(k => !mb.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var changed = ma.Keys.Where(k => mb.ContainsKey(k) && mb[k] != ma[k]).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (added.Count + removed.Count + changed.Count > 0)
            Entries.Add(new Entry(name, added.Count, removed.Count, changed.Count, added, removed, changed));
    }

    public IEnumerable<string> Lines()
    {
        foreach (var e in Entries)
        {
            var parts = new List<string>();
            if (e.Added > 0) parts.Add($"追加 {e.Added} ({string.Join(", ", e.AddedIds.Take(5))}{(e.Added > 5 ? " …" : "")})");
            if (e.Removed > 0) parts.Add($"削除 {e.Removed} ({string.Join(", ", e.RemovedIds.Take(5))}{(e.Removed > 5 ? " …" : "")})");
            if (e.Changed > 0) parts.Add($"変更 {e.Changed} ({string.Join(", ", e.ChangedIds.Take(5))}{(e.Changed > 5 ? " …" : "")})");
            yield return $"{e.Collection}: {string.Join(" / ", parts)}";
        }
    }

    public static string Counts(Definition d) =>
        $"ユースケース {d.UseCases.Count} ・ 事例 {d.Cases.Count} ・ 技術 {d.Technologies.Count} ・ IoT 機器 {d.IotDevices.Count} ・ 規制 {d.Regulations.Count} ・ 統計 {d.Stats.Count} ・ 部品 {d.Components.Count} ・ パターン {d.Patterns.Count} ・ 情報源 {d.Sources.Count} ・ 出典 {d.Facts.Count}";
}

/// <summary>
/// 出典ページの一節の最新の確認結果 (データフォルダ\state\fact-status.json)。
/// 画面で「要確認」の札を出すために使う。どちらの保存先へダウンロードしても更新する。
/// </summary>
public sealed class FactStatusBook
{
    public sealed class Entry
    {
        public bool Found { get; set; }
        public DateTimeOffset CheckedAt { get; set; }
        public List<string> Nearest { get; set; } = [];
        public string Store { get; set; } = "";

        /// <summary>利用者が「確認済み (定義はこのままでよい)」にした日時。</summary>
        public DateTimeOffset? AcknowledgedAt { get; set; }
    }

    public Dictionary<string, Entry> Facts { get; set; } = [];

    public static string PathOf(string dataRoot) => Path.Combine(dataRoot, "state", "fact-status.json");

    public static FactStatusBook Load(string dataRoot)
    {
        var p = PathOf(dataRoot);
        try
        {
            if (File.Exists(p)) return JsonSerializer.Deserialize<FactStatusBook>(File.ReadAllText(p), Definition.Json) ?? new();
        }
        catch (JsonException)
        {
        }
        return new();
    }

    public void Save(string dataRoot)
    {
        var p = PathOf(dataRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, JsonSerializer.Serialize(this, Definition.Json));
    }

    public void Update(IEnumerable<FactCheckRecord> checks, DateTimeOffset at, StoreKind store)
    {
        foreach (var c in checks)
        {
            Facts.TryGetValue(c.FactId, out var old);
            Facts[c.FactId] = new Entry
            {
                Found = c.Found,
                CheckedAt = at,
                Nearest = c.Nearest,
                Store = StoreNames.Name(store),
                // 見つからない状態が続く限り、確認済みの印は残す
                AcknowledgedAt = !c.Found && old is { Found: false } ? old.AcknowledgedAt : null,
            };
        }
    }

    /// <summary>一節が見つからず、まだ人が確かめていない。</summary>
    public bool NeedsReview(string? factId) =>
        factId is not null && Facts.TryGetValue(factId, out var e) && !e.Found && e.AcknowledgedAt is null;

    public string StatusText(string? factId)
    {
        if (factId is null || !Facts.TryGetValue(factId, out var e)) return "未確認";
        if (e.Found) return $"一致 ({e.CheckedAt.ToLocalTime():yyyy-MM-dd})";
        return e.AcknowledgedAt is null ? $"要確認 ({e.CheckedAt.ToLocalTime():yyyy-MM-dd})" : $"不一致・確認済み ({e.AcknowledgedAt.Value.ToLocalTime():yyyy-MM-dd})";
    }
}
