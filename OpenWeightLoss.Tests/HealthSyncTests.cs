using OpenWeightLoss.Core;
using Xunit;
using System.Text.Json;

public class HealthSyncTests
{
    static readonly DateOnly Day = new(2026,12,29);
    static Plan NewPlan() => Planner.Create(new(new Goal(56,Sex.Male,156,80,70,
        Day.AddDays(-35),Day.AddDays(100),1.6,Strategy.Remaining),true));
    static HealthSample Sample(string kind,double value=0,int start=0,int end=120,string source="watch") =>
        new(Guid.NewGuid(),kind,source,Day,new TimeOnly(12,0),start*60000L,end*60000L,value,null);
    static HealthBatch Batch(params HealthSample[] samples) => new(Day.AddDays(-29),["Weight","Meal","Workout"],samples);

    [Fact]
    public void MatchingWorkoutUsesOnlyOneEnergySourceAndDeductsUsualCalories()
    {
        var p = NewPlan();
        var session = Sample("Workout");
        var data = Batch(session,Sample("Active",400),Sample("Total",500),Sample("Total",500),
            Sample("Total",2500,0,1440),Sample("Total",900,source:"other"),Sample("Workout",source:"other"));
        // Both providers record the same workout. Keep a single non-overlapping session.
        var single = data with { Samples=data.Samples.Where(s=>s.Kind!="Workout" || s.Source=="watch").ToArray() };
        Assert.Equal(1,HealthSync.Import(p,single,Day).Added);
        var entry = p.Entries.Single(e=>e.Id==session.Id);
        Assert.Equal(300,entry.Activity);
        Assert.Equal(120,entry.DurationMinutes);
        Assert.Equal(500,entry.TotalBurned);
        var version = p.Version;
        Assert.False(HealthSync.Import(p,single,Day).Changed);
        Assert.Equal(version,p.Version);
        HealthSync.Import(p,data,Day);
        Assert.Single(p.Entries,e=>e.HealthKind!=null);
    }

    [Fact]
    public void ActiveEnergyAlreadyExcludesRestingCalories()
    {
        var plan = NewPlan();
        var s = Sample("Workout");
        HealthSync.Import(plan,Batch(s,Sample("Active",100,0,60),Sample("Active",275,60,120)),Day);
        var entry = plan.Entries.Single(e=>e.Id==s.Id);
        Assert.Equal("Active",entry.HealthKind);
        Assert.Equal(300,entry.Activity);
        var copy = SyncEngine.Read(JsonSerializer.Serialize(plan),Day);
        Assert.Contains(entry,copy.Entries);
    }

    [Fact]
    public void NoWorkoutMeansNoDailyTotalOrUnrelatedBurn()
    {
        var plan = NewPlan();
        var result = HealthSync.Import(plan,Batch(Sample("Workout"),Sample("Total",2500,0,1440),
            Sample("Active",350,source:"different")),Day);
        Assert.False(result.Changed);
        Assert.Equal(1,result.Skipped);
    }

    [Fact]
    public void RefreshUpdatesInPlaceAndRespectsPermissionWindowAndManualDeletes()
    {
        var plan = NewPlan();
        var meal=Sample("Meal",200);
        var weight=Sample("Weight",78.4);
        var old=Sample("Meal",100) with { Date=Day.AddDays(-29) };
        Assert.Equal(3,HealthSync.Import(plan,Batch(meal,weight,old),Day).Added);
        var update = new HealthBatch(Day,["Meal"],[meal with { Value=500 }]);
        Assert.Equal(1,HealthSync.Import(plan,update,Day).Updated);
        Assert.Equal(500,plan.Entries.Single(e=>e.Id==meal.Id).Calories);
        Assert.Contains(plan.Entries,e=>e.Id==weight.Id);
        Assert.Contains(plan.Entries,e=>e.Id==old.Id);
        Planner.Record(plan,new Entry(Day,null,null){Id=meal.Id},Day);
        Assert.False(HealthSync.Import(plan,update,Day).Changed);
        Assert.Equal(1,HealthSync.Import(plan,new HealthBatch(Day,["Weight"],[]),Day).Removed);
        Assert.DoesNotContain(plan.Entries,e=>e.Id==weight.Id);
        Assert.Equal(2,plan.Entries.Count);
    }
}
