using System.Text.Json;
using OpenWeightLoss.Core;
using Xunit;

public class SyncTests
{
    static readonly DateOnly Today = new(2026,1,10);
    static readonly Goal Goal = new(35,Sex.Male,180,90,80,Today,Today.AddDays(140),1.6,Strategy.Remaining);
    static Plan New() => Planner.Create(new(Goal,false));
    static Plan Clone(Plan p) => SyncEngine.Read(JsonSerializer.Serialize(p),Today);

    [Fact]
    public void ImportsLegacyAccountAndLocalPlansAndRejectsInvalidRecords()
    {
        var p = New();
        var legacy = JsonSerializer.Serialize(new {p.Goal,p.Entries,p.Revisions,p.Version},JsonSerializerOptions.Web);
        var read = SyncEngine.Read(legacy,Today);
        Assert.NotEqual(Guid.Empty,read.Id);
        Assert.Equal(read.Id,Clone(read).Id);
        Assert.Equal(p.Entries,read.Entries);
        p.Entries.Add(p.Entries[0]);
        Assert.Throws<ArgumentException>(()=> Clone(p));
        p.Entries.Clear();
        p.Entries.Add(new(Today,null,-1));
        Assert.Throws<ArgumentException>(()=> Clone(p));
        p.Entries.Clear();
        p.Revisions.Add(new(Today,Strategy.Date,[]));
        Assert.Throws<ArgumentException>(()=> Clone(p));
    }

    [Fact]
    public void EmptyAndIndependentPlansRequireDifferentDecisions()
    {
        var a = New();
        var b = New();
        Assert.Equal(a.Id,SyncEngine.Merge(null,a,null,Today).Plan!.Id);
        Assert.Equal(b.Id,SyncEngine.Merge(null,null,b,Today).Plan!.Id);
        Assert.Null(SyncEngine.Merge(null,null,null,Today).Plan);
        var prompt = SyncEngine.Merge(null,a,b,Today);
        Assert.Null(prompt.Plan);
        Assert.Equal("plan",Assert.Single(prompt.Conflicts).Key);
        Assert.Equal(b.Id,SyncEngine.Merge(null,a,b,Today,"phone").Plan!.Id);
        Assert.Single(SyncEngine.Merge(null,a,b,Today,"computer").Plan!.Entries);
        var both = SyncEngine.Merge(null,a,b,Today,"combine-phone").Plan!;
        Assert.Equal(2,both.Entries.Count);
        Assert.Equal(b.Id,both.Id);
        b.Goal = b.Goal with { Start=Today.AddDays(-1) };
        b.Entries.Add(new(Today.AddDays(-1),null,200));
        Assert.Equal(1,SyncEngine.Merge(null,a,b,Today,"combine-computer").Excluded);
        Assert.Single(a.Entries);
    }

    [Fact]
    public void IndependentChangesConvergeAndRetryDoesNotDuplicate()
    {
        var original = New();
        var a = Clone(original);
        var b = Clone(original);
        Planner.Record(a,new(Today,null,300),Today);
        Planner.Record(b,new(Today,null,null,250),Today);
        Planner.Record(a,a.Entries[0] with {Weight=89.7},Today);
        var result = SyncEngine.Merge(original,a,b,Today);
        Assert.Empty(result.Conflicts);
        var both = result.Plan!;
        Assert.Equal(3,both.Entries.Count);
        Assert.Equal(89.7,Planner.Totals(both).Single().Weight);
        var again = SyncEngine.Merge(original,a,Clone(both),Today);
        Assert.Empty(again.Conflicts);
        Assert.Equal(both.Entries,again.Plan!.Entries);
    }

    [Fact]
    public void DeletionPersistsAndAConcurrentEditRequiresAChoice()
    {
        var initial = New();
        var a = Clone(initial);
        var b = Clone(initial);
        var entry = initial.Entries[0];
        Planner.Record(a,entry with {Weight=null},Today);
        var removed = SyncEngine.Merge(initial,a,b,Today);
        Assert.Empty(removed.Conflicts);
        Assert.Empty(removed.Plan!.Entries);
        Assert.Contains(entry.Id,removed.Plan.Deleted);
        Planner.Record(b,entry with {Weight=89},Today);
        var conflict = SyncEngine.Merge(initial,a,b,Today);
        Assert.Equal("Deleted",Assert.Single(conflict.Conflicts).Computer);
        var result = SyncEngine.Merge(initial,a,b,Today,choices:new Dictionary<string,string>{{entry.Id.ToString(),"phone"}});
        Assert.Empty(result.Conflicts);
        Assert.Equal(89,Assert.Single(result.Plan!.Entries).Weight);
        Assert.Empty(result.Plan.Deleted);
    }

    [Fact]
    public void ScheduleAndEntryChoicesAreIndependent()
    {
        var initial = New();
        var a = Clone(initial);
        var b = Clone(initial);
        a.Goal = a.Goal with {Strategy=Strategy.Week};
        b.Goal = b.Goal with {Strategy=Strategy.Date};
        a.Entries[0] = a.Entries[0] with {Weight=88};
        b.Entries[0] = b.Entries[0] with {Weight=87};
        Assert.Equal(2,SyncEngine.Merge(initial,a,b,Today).Conflicts.Count);
        var picks = new Dictionary<string,string>{{"schedule","computer"},{a.Entries[0].Id.ToString(),"phone"}};
        var result = SyncEngine.Merge(initial,a,b,Today,choices:picks);
        Assert.Empty(result.Conflicts);
        Assert.Equal(Strategy.Week,result.Plan!.Goal.Strategy);
        Assert.Equal(87,result.Plan.Entries[0].Weight);
    }
}
