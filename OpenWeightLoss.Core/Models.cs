using System.Text.Json.Serialization;

namespace OpenWeightLoss.Core;

public enum Sex { Female, Male }
public enum Strategy { Remaining, Week, Date }

public record Goal(int Age, Sex Sex, double Height, double Weight, double Target,
    DateOnly Start, DateOnly Finish, double Activity, Strategy Strategy);

public record Entry(DateOnly Date, double? Weight, int? Calories, int? Activity = null,
    string? Label = null, TimeOnly Time = default)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HealthKind { get; init; }
    // Activity remains the net amount used by the planner and older clients.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DurationMinutes { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TotalBurned { get; init; }
}
public record Segment(DateOnly Start, double Weight, DateOnly End, double Target)
{
    [JsonIgnore]
    public int Days => End.DayNumber - Start.DayNumber;
    [JsonIgnore]
    public double Ratio => Math.Pow(Target / Weight, 1d / Days);
    public double At(DateOnly date) => date >= End ? Target : date <= Start ? Weight :
        Weight * Math.Pow(Ratio, date.DayNumber - Start.DayNumber);
}

public record Revision(DateOnly Date, Strategy Strategy, Segment[] Path)
{
    [JsonIgnore]
    public DateOnly Finish => Path[^1].End;
    public double At(DateOnly date) => (Path.FirstOrDefault(s => s.End >= date) ?? Path[^1]).At(date);
}

public record Assessment(double WeeklyKg, double WeeklyPercent, int Maintenance, int? Budget,
    bool Impossible, bool Rapid, bool LowIntake, DateOnly? Alternative)
{
    public bool TrackingOnly => Impossible || Rapid || LowIntake;
}

public record Proposal(Revision Revision, string Reason);
public record Day(DateOnly Date, double Original, double Scheduled, double? Weight, int? Calories,
    double? Average, double? Theoretical, int? Budget, int? Activity);

public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public HashSet<Guid> Deleted { get; set; } = [];
    public required Goal Goal { get; set; }
    public List<Entry> Entries { get; set; } = [];
    public List<Revision> Revisions { get; set; } = [];
    public Proposal? Pending { get; set; }
    public DateOnly? LastReview { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();

    [JsonIgnore]
    public Revision Original => new(Goal.Start, Goal.Strategy,
        [new(Goal.Start, Goal.Weight, Goal.Finish, Goal.Target)]);
    [JsonIgnore]
    public Revision Current => Revisions.LastOrDefault() ?? Original;
    public Revision AsOf(DateOnly day) => Revisions.LastOrDefault(r => r.Date <= day) ?? Original;
}

public record CreatePlan(Goal Goal, bool Acknowledged);
public record Edit(Guid Version, Entry? Entry = null, Strategy? Strategy = null, bool? Accept = null);
