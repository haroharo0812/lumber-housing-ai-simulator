using System.Text;
using LumberAiSim.Core.Fetch;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Official;

namespace LumberAiSim.Tests;

public class ParserTests
{
    [Fact]
    public void Rss2_with_cdata_timezone_abbreviation_and_japanese_date()
    {
        var items = FeedParsers.ParseFeed(TestData.FixtureBytes("rss2.xml"));
        Assert.Equal(3, items.Count);
        Assert.Equal("guid-1", items[0].Key);
        Assert.Equal("Route telemetry to Event Hubs.", items[0].Summary);
        Assert.Equal("IoT", items[0].Category);
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 9, 0, 0, TimeSpan.FromHours(-7)), items[1].Published);
        Assert.Equal("https://example.com/storage", items[1].Key);
        Assert.Equal(new DateTimeOffset(2026, 10, 18, 0, 0, 0, TimeSpan.FromHours(9)), items[2].Published);
    }

    [Fact]
    public void Atom_and_rdf_feeds_are_parsed()
    {
        var atom = FeedParsers.ParseFeed(TestData.FixtureBytes("atom.xml"));
        Assert.Single(atom);
        Assert.Equal("http://arxiv.org/abs/2610.12345v1", atom[0].Link);
        Assert.Contains("cs.CV", atom[0].Category);
        Assert.Contains("Taro Yamada", atom[0].Category);
        var rdf = FeedParsers.ParseFeed(TestData.FixtureBytes("rdf.xml"));
        Assert.Single(rdf);
        Assert.Equal("https://www.soumu.go.jp/menu_news/s-news/01.html", rdf[0].Link);
        Assert.Equal(2026, rdf[0].Published!.Value.Year);
    }

    [Fact]
    public void Xml_with_external_entities_is_not_resolved()
    {
        var xxe = "<?xml version=\"1.0\"?><!DOCTYPE rss [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]><rss><channel><item><title>&xxe;</title><link>https://e.com</link></item></channel></rss>";
        Assert.ThrowsAny<System.Xml.XmlException>(() => FeedParsers.ParseFeed(Encoding.UTF8.GetBytes(xxe)));
    }

    [Fact]
    public void Azure_prices_skip_reservation_and_diff_marks_changes()
    {
        var now = PriceParsers.ParseAzure(TestData.FixtureBytes("azure-prices.json"));
        Assert.Equal(3, now.Count);
        Assert.All(now, p => Assert.Equal("azure", p.Provider));
        Assert.Equal("Foundry Models", now[0].Service);
        Assert.Equal("2026-03-01", now[0].EffectiveDate);
        var before = PriceParsers.ParseAzure(TestData.FixtureBytes("azure-prices.json"));
        before[0].Price = 300;
        before.RemoveAt(1);
        var changed = PriceParsers.Diff(now, before, "https://x");
        Assert.Equal(2, changed.Count);
        Assert.Contains(changed, c => c.Tag == "値上げ");
        Assert.Contains(changed, c => c.Tag == "新メーター");
        Assert.True(now[0].IsChanged);
        Assert.Equal(300, now[0].PrevPrice);
        Assert.True(now[1].IsNew);
    }

    [Fact]
    public void Aws_offer_index_yields_ondemand_dimensions_with_ranges()
    {
        var rows = PriceParsers.ParseAwsOffer(TestData.FixtureBytes("aws-offer.json"));
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal("USD", r.Currency));
        Assert.Contains(rows, r => r.Sku == "APN1-Messages" && r.Meter.Contains("[1000000000〜]", StringComparison.Ordinal) && Math.Abs(r.Price - 0.00000096) < 1e-12);
        Assert.Contains(rows, r => r.Sku == "APN1-ConnectionMinutes" && r.Unit == "Minutes" && r.Region == "Asia Pacific (Tokyo)");
        Assert.Equal("AWSIoT", rows[0].Service);
    }

    [Fact]
    public void Frankfurter_hf_and_github_are_parsed()
    {
        var fx = DataParsers.ParseFrankfurter(Encoding.UTF8.GetBytes("{\"amount\":1.0,\"base\":\"USD\",\"date\":\"2026-10-23\",\"rates\":{\"JPY\":156.8}}"));
        Assert.Single(fx);
        Assert.Equal("USD/JPY", fx[0].Series);
        Assert.Equal(156.8, fx[0].Value);
        var hf = DataParsers.ParseHfModels(TestData.FixtureBytes("hf-models.json"));
        Assert.Equal(2, hf.Count);
        Assert.Equal("人気", hf[0].Tag);
        Assert.Equal("https://huggingface.co/sbintuitions/sarashina2-7b", hf[1].Link);
        var gh = DataParsers.ParseGithubReleases(TestData.FixtureBytes("github-releases.json"));
        Assert.Equal(2, gh.Count);
        Assert.Equal("v0.12.0", gh[0].Title);
        Assert.Contains("プレリリース", gh[1].Title);
    }

    [Fact]
    public void Giteki_json_and_xml_rows_become_devices_with_default_columns()
    {
        var src = new SourceDef { Id = "g", Name = "技適", Kind = "giteki" };
        var json = DataParsers.ParseDeviceList(TestData.FixtureBytes("giteki.json"), src);
        Assert.Equal(2, json.Count);
        Assert.Equal("SORACOM GPS マルチユニット", json[0].Name);
        Assert.Equal("株式会社ソラコム", json[0].Vendor);
        Assert.Equal("001-A12345", json[0].CertNo);
        Assert.Contains("特定無線設備", json[0].Radio);
        Assert.Equal("技適 Web-API", json[0].Source);
        var xml = DataParsers.ParseDeviceList(TestData.FixtureBytes("giteki.xml"), src);
        Assert.Single(xml);
        Assert.Equal("2JCIE-BU01", xml[0].Name);
        Assert.Equal("オムロン株式会社", xml[0].Vendor);
        var prev = new List<Core.Store.DeviceRecord> { json[0] };
        Assert.Equal(1, DataParsers.MarkNewDevices(json, prev));
        Assert.True(json[1].IsNew);
    }

    [Fact]
    public void Page_list_regex_extracts_device_names_once()
    {
        var src = new SourceDef { Id = "p", Name = "一覧", Kind = "page-list", Publisher = "X 社", Params = new() { ["itemRegex"] = @"(?<name>[A-Z]{2,4}-\d{3,4}[A-Z]{0,2})", ["category"] = "温湿度・環境センサー" } };
        var text = "製品一覧\nAM307 温湿度センサー\nEM-300TH 温湿度\nEM-300TH (再掲)\nUG65 ゲートウェイ\n";
        var devices = DataParsers.ExtractDevicesFromPage(text, src);
        Assert.Single(devices);
        Assert.Equal("EM-300TH", devices[0].Name);
        Assert.Equal("X 社", devices[0].Vendor);
        Assert.Equal("温湿度・環境センサー", devices[0].Category);
    }

    [Fact]
    public void Official_text_matches_japanese_anchor_regardless_of_spaces()
    {
        var text = OfficialText.Normalize(TestData.PageHtml(), isHtml: true);
        Assert.DoesNotContain("var x", text);
        Assert.True(OfficialText.Contains(text, "The S1 tier allows 400,000 messages per day per unit"));
        Assert.True(OfficialText.Contains(text, "メッセージは 4 KB 単位で数えられ"));
        Assert.True(OfficialText.Contains(text, "メッセージは4KB単位で数えられ"));
        Assert.False(OfficialText.Contains(text, "メッセージは 8 KB 単位"));
        var nearest = OfficialText.Nearest(text, "メッセージは 8 KB 単位で数えられ");
        Assert.NotEmpty(nearest);
        Assert.Equal("IoT Hub の価格", OfficialText.TitleOf(TestData.PageHtml(), text));
    }

    [Fact]
    public void Decode_handles_shift_jis_pages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var sjis = Encoding.GetEncoding(932).GetBytes("<html><head><meta charset=\"Shift_JIS\"></head><body>木材の価格</body></html>");
        Assert.Contains("木材の価格", OfficialText.Decode(sjis, "text/html"));
        var utf8 = Encoding.UTF8.GetBytes("<html><body>日本語</body></html>");
        Assert.Contains("日本語", OfficialText.Decode(utf8, ""));
    }

    [Fact]
    public void Analyzer_checks_facts_on_pages_and_hashes_pdfs()
    {
        var def = TestData.Small();
        var pageSrc = Analyzer.PageSources(def);
        Assert.Equal(2, pageSrc.Count);
        var page = pageSrc.Single(s => s.Kind == "page");
        var a = Analyzer.Analyze(page, Encoding.UTF8.GetBytes(TestData.PageHtml(withAnchor2: false)), null, def, "text/html");
        Assert.Equal(2, a.Checks.Count);
        Assert.Equal(1, a.FactMissing);
        Assert.Contains("一節 1/2 一致", a.Summary);
        var pdf = pageSrc.Single(s => s.Kind == "pdf");
        var body = Encoding.ASCII.GetBytes("%PDF-1.7 test");
        var b = Analyzer.Analyze(pdf, body, body, def);
        Assert.Contains("前回と同じ", b.Summary);
    }

    [Fact]
    public void Analyzer_keeps_new_and_keyword_items_for_feeds()
    {
        var def = TestData.Small();
        var src = def.Source("rss-a")!;
        var a = Analyzer.Analyze(src, TestData.FixtureBytes("rss2.xml"), null, def);
        Assert.Equal(3, a.ItemCount);
        Assert.Equal(2, a.Items.Count); // IoT と OpenAI に当たる 2 件 (Storage は語に当たらず新着判定も無い)
        var prev = Encoding.UTF8.GetBytes(TestData.Fixture("rss2.xml").Replace("guid-3", "guid-old"));
        var b = Analyzer.Analyze(src, TestData.FixtureBytes("rss2.xml"), prev, def);
        Assert.Equal(1, b.NewCount);
        Assert.Contains(b.Items, i => i.Key == "guid-3" && i.IsNew);
    }
}
