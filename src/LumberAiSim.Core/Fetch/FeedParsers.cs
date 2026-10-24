using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using LumberAiSim.Core.Store;

namespace LumberAiSim.Core.Fetch;

/// <summary>
/// RSS 2.0 / RSS 1.0 (RDF) / Atom から項目を取り出す (Azure Updates、AWS What's New、Google Cloud リリースノート、
/// OpenAI News、経産省 Atom、総務省 news.rdf、林野庁 rss.xml、arXiv API など)。
/// XML は DTD と外部実体を読まない設定で開く (XXE 対策)。
/// </summary>
public static partial class FeedParsers
{
    public static XDocument LoadXml(byte[] body)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
        };
        using var ms = new MemoryStream(Datasets.NoBom(body).ToArray());
        using var reader = XmlReader.Create(ms, settings);
        return XDocument.Load(reader);
    }

    public static List<FeedItem> ParseFeed(byte[] body)
    {
        var doc = LoadXml(body);
        var root = doc.Root ?? throw new InvalidDataException("XML が空。");
        var list = new List<FeedItem>();
        IEnumerable<XElement> items = root.Name.LocalName switch
        {
            "feed" => root.Elements().Where(e => e.Name.LocalName == "entry"),
            "RDF" => root.Elements().Where(e => e.Name.LocalName == "item"),
            _ => root.Descendants().Where(e => e.Name.LocalName == "item"),
        };
        foreach (var e in items)
        {
            string? V(params string[] names) => e.Elements().FirstOrDefault(x => names.Contains(x.Name.LocalName))?.Value.Trim();
            var link = V("link");
            if (string.IsNullOrEmpty(link))
            {
                var alt = e.Elements().Where(x => x.Name.LocalName == "link").ToList();
                link = (alt.FirstOrDefault(x => x.Attribute("rel")?.Value is null or "alternate") ?? alt.FirstOrDefault())?.Attribute("href")?.Value ?? "";
            }
            if (string.IsNullOrEmpty(link)) link = e.Attribute(XName.Get("about", "http://www.w3.org/1999/02/22-rdf-syntax-ns#"))?.Value ?? "";
            var title = Clean(V("title") ?? "");
            var guid = V("guid", "id");
            var cats = e.Elements().Where(x => x.Name.LocalName is "category" or "subject")
                .Select(x => x.Attribute("term")?.Value ?? x.Value).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim());
            var authors = e.Elements().Where(x => x.Name.LocalName is "author" or "creator").Select(x => Clean(x.Value)).Where(s => s.Length > 0);
            list.Add(new FeedItem
            {
                Key = !string.IsNullOrEmpty(guid) ? guid : !string.IsNullOrEmpty(link) ? link : title,
                Title = title,
                Link = link,
                Published = ParseDate(V("pubDate", "published", "updated", "date", "issued")),
                Summary = Shorten(Clean(V("description", "summary", "content", "encoded") ?? ""), 600),
                Category = string.Join(", ", cats.Concat(authors.Take(3)).Distinct().Take(8)),
            });
        }
        return list;
    }

    /// <summary>HTML 断片をただの文字列にする。</summary>
    public static string Clean(string s)
    {
        if (s.Length == 0) return s;
        s = TagRx().Replace(s, " ");
        s = WebUtility.HtmlDecode(s);
        return SpaceRx().Replace(s, " ").Trim();
    }

    public static string Shorten(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public static DateTimeOffset? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        // 2026年10月24日 のような和文の日付は日本時間として読む (先に判定しないと UTC として読まれる)
        if (s.Contains('年'))
        {
            var jm = JaDateRx().Match(s);
            if (jm.Success && int.TryParse(jm.Groups[1].Value, out var jy) && int.TryParse(jm.Groups[2].Value, out var jmo) && int.TryParse(jm.Groups[3].Value, out var jd))
            {
                try
                {
                    return new DateTimeOffset(jy, jmo, jd, 0, 0, 0, TimeSpan.FromHours(9));
                }
                catch (ArgumentOutOfRangeException)
                {
                }
            }
        }
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) return d;
        // RFC 822 の "GMT"/"Z" 以外の略号 (PST・EDT など) は時差に置き換えてから読む
        var m = Rfc822Rx().Match(s);
        if (m.Success)
        {
            var zone = m.Groups[2].Value switch
            {
                "EST" => "-05:00", "EDT" => "-04:00", "CST" => "-06:00", "CDT" => "-05:00",
                "MST" => "-07:00", "MDT" => "-06:00", "PST" => "-08:00", "PDT" => "-07:00",
                "JST" => "+09:00", "UT" or "UTC" or "GMT" or "Z" => "+00:00", _ => null,
            };
            if (zone is not null && DateTimeOffset.TryParse(m.Groups[1].Value + " " + zone, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
        }
        // 2026年10月24日 / 2026.10.24 / 2026/10/24
        var j = JaDateRx().Match(s);
        if (j.Success && int.TryParse(j.Groups[1].Value, out var y) && int.TryParse(j.Groups[2].Value, out var mo) && int.TryParse(j.Groups[3].Value, out var da))
        {
            try
            {
                return new DateTimeOffset(y, mo, da, 0, 0, 0, TimeSpan.FromHours(9));
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }
        return null;
    }

    public static string Utf8(byte[] body) => Encoding.UTF8.GetString(body);

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRx();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRx();

    [GeneratedRegex(@"^(.*\d{1,2}:\d{2}(?::\d{2})?)\s+([A-Z]{1,4})$")]
    private static partial Regex Rfc822Rx();

    [GeneratedRegex(@"(\d{4})[年./\-](\d{1,2})[月./\-](\d{1,2})")]
    private static partial Regex JaDateRx();
}

public static class Datasets
{
    public static ReadOnlyMemory<byte> NoBom(byte[] body) =>
        body.Length >= 3 && body[0] == 0xEF && body[1] == 0xBB && body[2] == 0xBF ? body.AsMemory(3) : body;
}
