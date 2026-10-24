using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LumberAiSim.Core.Official;

/// <summary>取ってきた本文の整え方と、出典の一節 (Anchor) の探し方。ネットワークとは切り離してテストできる。
/// research/verify_anchor.py と同じ正規化 (HTML はブロック要素で改行してタグを外す、比較は記号と空白を取り除いた形)。</summary>
public static partial class OfficialText
{
    static OfficialText()
    {
        // Shift_JIS (官公庁の古いページ) を読めるようにする
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>
    /// 比べるための正規化。改行を LF にそろえ、行末の空白を落とし、空行の連続を 1 つにする。
    /// HTML はタグを外して本文の文字だけにする。
    /// </summary>
    public static string Normalize(string raw, bool isHtml)
    {
        var text = isHtml ? HtmlToText(raw) : raw;
        var sb = new StringBuilder();
        var blank = 0;
        foreach (var line0 in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = line0.TrimEnd();
            if (line.Length == 0)
            {
                if (++blank > 1) continue;
            }
            else blank = 0;
            sb.Append(line).Append('\n');
        }
        return sb.ToString().Trim('\n') + "\n";
    }

    public static bool LooksLikeHtml(string raw)
    {
        var head = raw.Length > 600 ? raw[..600] : raw;
        return head.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) || head.Contains("<html", StringComparison.OrdinalIgnoreCase)
               || head.Contains("<head", StringComparison.OrdinalIgnoreCase);
    }

    public static bool LooksLikePdf(byte[] body) => body.Length > 4 && body[0] == (byte)'%' && body[1] == (byte)'P' && body[2] == (byte)'D' && body[3] == (byte)'F';

    /// <summary>HTML を、ブロック要素ごとに改行した本文の文字列にする (script・style・head は捨てる)。</summary>
    public static string HtmlToText(string html)
    {
        var s = DropBlocks().Replace(html, " ");
        s = BlockTags().Replace(s, "\n");
        s = AnyTag().Replace(s, " ");
        s = WebUtility.HtmlDecode(s);
        var sb = new StringBuilder();
        foreach (var line in s.Split('\n'))
        {
            var t = Spaces().Replace(line, " ").Trim();
            if (t.Length > 0) sb.Append(t).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>取得したバイト列を文字列にする (charset の指定、UTF-8、Shift_JIS の順に試す)。</summary>
    public static string Decode(byte[] body, string contentType)
    {
        var start = body.Length >= 3 && body[0] == 0xEF && body[1] == 0xBB && body[2] == 0xBF ? 3 : 0;
        var span = body.AsSpan(start);
        var charset = CharsetRx().Match(contentType ?? "");
        if (!charset.Success)
        {
            var head = Encoding.ASCII.GetString(span[..Math.Min(span.Length, 3000)]);
            charset = MetaCharsetRx().Match(head);
        }
        if (charset.Success)
        {
            try
            {
                var enc = Encoding.GetEncoding(charset.Groups[1].Value);
                return enc.GetString(span);
            }
            catch (ArgumentException)
            {
            }
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span);
        }
        catch (DecoderFallbackException)
        {
            try
            {
                return Encoding.GetEncoding(932).GetString(span);
            }
            catch (ArgumentException)
            {
                return Encoding.UTF8.GetString(span);
            }
        }
    }

    public static string Sha256(string normalized) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();

    /// <summary>一節が本文にあるか。記号 (* ` \) と空白 (全角を含む) を取り除いた形どうしで比べる。</summary>
    public static bool Contains(string normalized, string anchor) =>
        Squash(normalized).Contains(Squash(anchor), StringComparison.Ordinal);

    public static string Squash(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is '*' or '`' or '\\') continue;
            if (char.IsWhiteSpace(ch) || ch == '　') continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>
    /// 一節が見つからないとき、どこが変わったのか人が確かめやすいように、
    /// 一節の語 (英数字の語、または日本語の 2 文字の並び) を多く含む行を近い順に返す。
    /// </summary>
    public static List<string> Nearest(string normalized, string anchor, int max = 3)
    {
        var grams = Grams(anchor);
        if (grams.Count == 0) return [];
        return normalized.Split('\n')
            .Select(l => (Line: l.Trim(), Score: Grams(l).Count(grams.Contains) / (double)grams.Count))
            .Where(x => x.Score >= 0.4 && x.Line.Length > 0)
            .OrderByDescending(x => x.Score)
            .Take(max)
            .Select(x => x.Line.Length > 300 ? x.Line[..300] + "…" : x.Line)
            .ToList();
    }

    private static HashSet<string> Grams(string s)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in WordRx().Matches(s).Select(m => m.Value.ToLowerInvariant()).Where(w => w.Length > 2)) set.Add(m);
        var sq = Squash(s);
        for (var i = 0; i + 1 < sq.Length; i++)
            if (sq[i] >= 0x3000 && sq[i + 1] >= 0x3000) set.Add(sq.Substring(i, 2));
        return set;
    }

    /// <summary>ページの題名 (Markdown の最初の # 見出し、無ければ HTML の title)。</summary>
    public static string TitleOf(string raw, string normalized)
    {
        foreach (var line in normalized.Split('\n'))
            if (line.StartsWith("# ", StringComparison.Ordinal)) return line[2..].Trim();
        var m = TitleRx().Match(raw);
        return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Split(" | ")[0].Trim() : "";
    }

    [GeneratedRegex(@"<(script|style|head|noscript|svg)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DropBlocks();

    [GeneratedRegex(@"<\s*/?\s*(p|div|br|li|tr|h[1-6]|section|article|table|ul|ol|dt|dd|td|th)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTags();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"[ \t　]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[A-Za-z0-9][A-Za-z0-9\-\.]*")]
    private static partial Regex WordRx();

    [GeneratedRegex(@"charset=([\w\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex CharsetRx();

    [GeneratedRegex(@"charset=[""']?([\w\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex MetaCharsetRx();

    [GeneratedRegex(@"<title[^>]*>([^<]{1,300})</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitleRx();
}
