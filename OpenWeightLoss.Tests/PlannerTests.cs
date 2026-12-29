using OpenWeightLoss.Core;
using Xunit;
using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

public class PlannerTests
{
    static readonly DateOnly Start = new(2026, 1, 1);
    static readonly Goal Goal = new(35, Sex.Male, 180, 90, 80, Start, Start.AddDays(140), 1.6, Strategy.Remaining);

    [Fact]
    public void TimedWorkoutCountsOnlyAdditionalEnergyAndSurvivesSync()
    {
        var goal = Goal with { Age=56, Height=156, Weight=90, Target=70 };
        var plan = Planner.Create(new(goal,true));
        var date = Start.AddDays(2);
        Planner.Record(plan,new(date,80,null,Time:new(8,0)),date);
        Planner.Record(plan,new(date,85,null,Time:new(16,0)),date);
        var walk = new Entry(date,null,null,Time:new(12,0));
        Assert.Equal(2400,Planner.Maintenance(goal,80));
        var timed = Planner.AdjustActivity(plan,walk,500,120);
        Assert.Equal(300,timed.Activity);
        Assert.Equal(0,Planner.AdjustActivity(plan,walk,90,120).Activity);
        Planner.Record(plan,timed,date);
        Planner.Record(plan,new(date,null,null,50),date);
        var copy = SyncEngine.Read(System.Text.Json.JsonSerializer.Serialize(plan),date);
        Assert.Contains(timed,copy.Entries);
        Assert.Equal(350,Planner.Totals(copy).Single(e=>e.Date==date).Activity);
        Assert.Throws<ArgumentException>(()=>Planner.AdjustActivity(plan,walk,500,1441));
        Assert.Throws<ArgumentException>(()=>Planner.Record(plan,timed with {DurationMinutes=0},date));
    }

    [Fact]
    public void OriginalWorkbookMatchesEveryDay()
    {
        // Optional private fixture. Only the source workbook holds personal measurements.
        var path = Environment.GetEnvironmentVariable("OPENWEIGHTLOSS_WORKBOOK");
        if (path == null)
        {
            Assert.Equal(1855, Planner.Resting(Goal, 90));
            Assert.Equal(89.9, Planner.NextWeight(90, 2870, 2100), 8);
            return;
        }
        using var archive = ZipFile.OpenRead(path);
        using var stream = archive.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cells = XDocument.Load(stream).Descendants(ns + "c").ToDictionary(
            e => e.Attribute("r")!.Value, e => e.Element(ns + "v")?.Value);
        double Get(string address) => double.Parse(cells[address]!, CultureInfo.InvariantCulture);
        var g = Goal with { Height = Get("B2"), Age = (int)Get("A2"), Sex = (Sex)Get("D2") };
        double kg = Get("C2");
        Assert.Equal(Planner.KcalPerKg, Get("I2"));
        for (int row = 6; row <= 370; row++)
        {
            var resting = Planner.Resting(g, kg);
            Assert.Equal(Get($"B{row}"), kg, 8);
            kg = Planner.NextWeight(kg, resting + Get("G2"), resting * (1 - Get("F2") / 100));
        }
    }

    [Fact]
    public void HitsTargetAndRecalculatesIntake()
    {
        var series = Planner.Series(Planner.Create(new(Goal,false)), Start);
        Assert.Equal(141, series.Count);
        Assert.Equal(80, series[^1].Scheduled);
        Assert.Null(series[^1].Budget);
        Assert.True(series[0].Budget > series[^2].Budget);
        Assert.All(series.SkipLast(1), d => Assert.True(d.Budget > 1200));
    }

    [Fact]
    public void GuardrailsSeparateRiskFromImpossibleGoals()
    {
        var exactly = Goal with { Target = 90 * .98, Finish = Start.AddDays(7) };
        Assert.False(Planner.Assess(exactly).Rapid);
        var faster = exactly with { Target = exactly.Target - .01 };
        var result = Planner.Assess(faster);
        Assert.True(result.Rapid);
        Assert.False(result.Impossible);
        Assert.Null(result.Budget);
        Assert.Throws<ArgumentException>(() => Planner.Create(new(faster, false)));
        Assert.All(Planner.Series(Planner.Create(new(faster, true)), Start), d => Assert.Null(d.Budget));
        var earliest = result.Alternative!.Value;
        Assert.False(Planner.Assess(faster with { Finish = earliest }).TrackingOnly);
        Assert.True(Planner.Assess(faster with { Finish = earliest.AddDays(-1) }).TrackingOnly);
        var impossible = Goal with { Finish = Start.AddDays(1) };
        Assert.True(Planner.Assess(impossible).Impossible);
        Assert.Throws<ArgumentException>(() => Planner.Create(new(impossible, true)));
        Assert.Throws<ArgumentException>(() => Planner.Assess(Goal with { Target = 50 }));
        Assert.Throws<ArgumentException>(() => Planner.Assess(Goal with { Finish = Start }));
        Assert.Throws<ArgumentException>(() => Planner.Assess(Goal with { Age = 17 }));
    }

    [Fact]
    public void LowIntakeIsIndependentOfRapidLoss()
    {
        var g = Goal with { Sex = Sex.Female, Activity = 1.4, Finish = Start.AddDays(58) };
        var check = Planner.Assess(g);
        Assert.True(check.LowIntake);
        Assert.False(check.Rapid);
        Assert.Null(check.Budget);
    }

    [Fact]
    public void MultipleEntriesAggregateAndEditsNeverCreateMeasurements()
    {
        var p = Planner.Create(new(Goal,false));
        var today = Start.AddDays(4);
        var breakfast = new Entry(Start, null, 400);
        Planner.Record(p, breakfast, today);
        Planner.Record(p, new(Start,null,1200), today);
        Planner.Record(p, new(Start,null,null,300), today);
        var series = Planner.Series(p, today);
        Assert.Equal(1600, series[0].Calories);
        Assert.Equal(300, series[0].Activity);
        Assert.Equal(Planner.NextWeight(90, Planner.Maintenance(Goal,90)+300, 1600),series[1].Theoretical!.Value,8);
        Assert.Null(series[1].Weight);
        Assert.Null(series[1].Calories);
        Planner.Record(p, breakfast with { Calories = 500 },today);
        var edited = Planner.Series(p,today);
        Assert.Equal(1700, edited[0].Calories);
        Assert.NotEqual(series[2].Theoretical,edited[2].Theoretical);
        Assert.Equal(series[2].Original,edited[2].Original);
        Planner.Record(p, breakfast with { Calories = null },today);
        Assert.Equal(1200,Planner.Series(p,today)[0].Calories);
        Assert.Throws<ArgumentException>(() => Planner.Record(p,new(today.AddDays(1),88,null),today));
    }

    static Plan Deviating(Strategy strategy, double offset)
    {
        var p = Planner.Create(new(Goal with { Strategy = strategy },false));
        foreach (var i in new[] { 4, 5, 7 })
        {
            var date = Start.AddDays(i);
            Planner.Record(p,new(date,p.Original.At(date) + offset,null),date);
        }
        return p;
    }

    [Theory]
    [InlineData(.35, Strategy.Remaining)]
    [InlineData(-.35, Strategy.Remaining)]
    [InlineData(.35, Strategy.Week)]
    [InlineData(-.35, Strategy.Week)]
    [InlineData(.35, Strategy.Date)]
    [InlineData(-.35, Strategy.Date)]
    public void WeeklyReviewInBothDirections(double offset, Strategy strategy)
    {
        var p = Deviating(strategy,offset);
        var today = Start.AddDays(7);
        Adjustments.Review(p,today);
        if (strategy == Strategy.Date)
        {
            Assert.Empty(p.Revisions);
            Assert.NotNull(p.Pending);
            Assert.Equal(offset > 0,p.Pending.Revision.Finish > Goal.Finish);
            Adjustments.Apply(p,new(p.Version,Accept:true),today);
        }
        else Assert.Equal(Goal.Finish,p.Current.Finish);
        Assert.Single(p.Revisions);
        Assert.Equal(p.Original.At(today) + offset,p.Current.At(today),8);
        if (strategy == Strategy.Week) Assert.Equal(p.Original.At(today.AddDays(7)), p.Current.At(today.AddDays(7)),8);
        Adjustments.Review(p,today);
        Assert.Single(p.Revisions);
        Assert.Equal(Goal.Target,p.Current.At(p.Current.Finish));
    }

    [Fact]
    public void SpikeSparseDataAndRefusedChanges()
    {
        var p = Deviating(Strategy.Date, .5);
        var today = Start.AddDays(7);
        Adjustments.Review(p,today);
        Adjustments.Apply(p,new(p.Version,Accept:false),today);
        Assert.Null(p.Pending);
        Assert.Empty(p.Revisions);
        p = Deviating(Strategy.Remaining,0);
        p.Entries[^1] = p.Entries[^1] with { Weight = 105 };
        Adjustments.Review(p, today);
        Assert.Empty(p.Revisions);
        p.Entries.RemoveAt(1);
        Planner.Record(p, new(today,105,null),today);
        Assert.Null(Adjustments.Gap(p,today));
    }

    [Fact]
    public void RiskyCatchupRequiresAnAlternative()
    {
        var p = Deviating(Strategy.Week,2.5);
        Adjustments.Review(p,Start.AddDays(7));
        Assert.Equal(Strategy.Remaining,p.Pending!.Revision.Strategy);
        Assert.Empty(p.Revisions);
    }

    [Fact]
    public void AReviewDoesNotRepeatUntilNextWeek()
    {
        var plan = Deviating(Strategy.Remaining, .05);
        var today = Start.AddDays(7);
        Adjustments.Review(plan, today);
        Assert.Equal(today, plan.LastReview);
        foreach (var i in new[] { 8, 9, 10 })
        {
            var d = Start.AddDays(i);
            Adjustments.Apply(plan, new(plan.Version, Entry:new(d,plan.Original.At(d) + .5,null)),d);
        }
        Assert.Empty(plan.Revisions);
        Adjustments.Review(plan,Start.AddDays(14));
        Assert.Single(plan.Revisions);
    }

    [Fact]
    public void LateFinishNeedsConsentAndStaleProposalsDisappear()
    {
        var plan = Planner.Create(new(Goal,false));
        var end = Goal.Finish;
        foreach (var i in new[] { 4, 3, 1 }) Planner.Record(plan,new(end.AddDays(-i),82,null),end);
        Adjustments.Review(plan,end);
        Assert.True(plan.Pending!.Revision.Finish > end);
        Assert.Equal(end,plan.Current.Finish);
        Adjustments.Review(plan,end.AddDays(8));
        Assert.Null(plan.Pending);
        Assert.Equal(end,plan.Current.Finish);
    }

    [Fact]
    public void EarlyProgressNeverAsksForWeightGain()
    {
        var plan = Deviating(Strategy.Week,-2);
        var today = Start.AddDays(7);
        Adjustments.Review(plan,today);
        Assert.Single(plan.Revisions);
        var rows = Planner.Series(plan,today).Where(d => d.Date >= today).ToList();
        Assert.All(rows.Zip(rows.Skip(1)),pair => Assert.True(pair.Second.Scheduled <= pair.First.Scheduled));
    }
}
