using LumberAiSim.App;
using LumberAiSim.Core;
using LumberAiSim.Core.Diagram;
using LumberAiSim.Core.Model;
using LumberAiSim.Core.Report;
using LumberAiSim.Core.Simulation;

namespace LumberAiSim.Tests;

/// <summary>埋め込みの定義 (事前調査の結果) の品質と、画面が全タブ開けること。</summary>
public class BundledAndUiTests
{
    private static readonly Definition D = Definition.Bundled();

    [Fact]
    public void Bundled_definition_is_valid()
    {
        var r = DefinitionValidator.Validate(D);
        Assert.True(r.Ok, string.Join("\n", r.Errors.Take(30)));
    }

    [Fact]
    public void Bundled_definition_covers_segments_and_has_patterns_for_both_clouds()
    {
        Assert.Equal(DefinitionValidator.SegmentIds, D.Segments.OrderBy(s => s.Order).Select(s => s.Id));
        Assert.NotEmpty(D.UseCases);
        Assert.NotEmpty(D.Patterns);
        Assert.All(D.Patterns, p => Assert.NotEmpty(p.Variants));
        foreach (var p in D.Patterns)
        {
            Assert.All(p.Variants, v => Assert.NotEmpty(v.Components));
            Assert.All(p.Variants, v => Assert.True(v.Hops.Count >= 3, $"{p.Id}/{v.Cloud} の経路が少ない"));
        }
        Assert.Contains(D.Sources, s => s.Kind == "frankfurter");
        Assert.All(D.Sources, s => Assert.StartsWith("https://", s.Url));
    }

    [Fact]
    public void Validator_catches_broken_references()
    {
        var d = TestData.Small();
        Assert.True(DefinitionValidator.Validate(d).Ok, string.Join("\n", DefinitionValidator.Validate(d).Errors));
        var broken = d.Clone();
        broken.Cases[0].FactRef = "f-missing";
        broken.Components[0].Layer = "謎の層";
        broken.Patterns[0].Variants[0].Components[0].QtyRule = "magic";
        broken.Sources[0].Kind = "ftp";
        var r = DefinitionValidator.Validate(broken);
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains("f-missing", StringComparison.Ordinal));
        Assert.Contains(r.Errors, e => e.Contains("layer", StringComparison.Ordinal));
        Assert.Contains(r.Errors, e => e.Contains("数量規則", StringComparison.Ordinal));
        Assert.Contains(r.Errors, e => e.Contains("ftp", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_bundled_pattern_simulates_renders_and_reports()
    {
        var book = PriceBook.Default();
        foreach (var p in D.Patterns)
        {
            foreach (var cloud in new[] { "Azure", "AWS", "マルチ" })
            {
                var s = new Scenario { Name = p.Name, PatternIds = [p.Id], Cloud = cloud, Users = 300 };
                foreach (var cat in p.IotDeviceCategories) s.IotDevices[cat] = 100;
                s.HybridLink = "専用線 100Mbps";
                var r = Simulator.Run(s, D, book);
                Assert.True(r.Lines.Count > 0, $"{p.Id}/{cloud} に部品が無い");
                Assert.True(r.MonthlyJpy >= 0);
                var scene = ArchitectureLayout.Build(r, D);
                System.Xml.Linq.XDocument.Parse(SvgWriter.Write(scene));
                var html = HtmlReport.Write(r, D, new FactStatusBook(), "t");
                Assert.Contains(p.Name, html);
            }
        }
    }

    [Fact]
    public void Command_line_groups_pick_sources()
    {
        var all = CommandLine.Pick(D, null, "all");
        Assert.True(all.Count >= D.Sources.Count(s => s.Enabled));
        Assert.All(CommandLine.Pick(D, null, "price"), s => Assert.Equal("price", s.Group));
        Assert.All(CommandLine.Pick(D, null, "feeds"), s => Assert.NotEqual("page", s.Group));
        var first = D.Sources[0].Id;
        Assert.Single(CommandLine.Pick(D, first, null));
    }

    [Fact]
    public void Main_form_opens_every_tab_and_runs_a_simulation()
    {
        Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                using var tmp = new TempDir();
                var settings = Path.Combine(tmp.Path, "settings.json");
                new AppSettings { DataRoot = Path.Combine(tmp.Path, "data"), PriceSource = "None" }.Save(settings);
                var state = new AppState(settings);
                using var form = new MainForm(state, System.Diagnostics.Stopwatch.StartNew());
                form.CreateControl();
                foreach (TabPage page in form.Tabs.TabPages)
                {
                    form.Ensure(page);
                    Assert.Single(page.Controls);
                }
                state.AddPatternsToScenario(state.Definition.Patterns.Take(2).Select(p => p.Id));
                var r = Simulator.Run(state.Scenario, state.Definition, PriceBook.Default());
                var sim = (App.Tabs.SimulationTab)form.Tabs.TabPages[MainForm.TabSimulation].Controls[0];
                sim.ShowResult(r, "test");
                foreach (var u in state.Definition.UseCases.Take(3)) state.SelectUseCase(u.Id);
                state.Navigate(MainForm.TabCases);
                state.Navigate(MainForm.TabSimulation);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(error);
    }
}
