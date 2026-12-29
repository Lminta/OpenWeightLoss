using System.Text.Json;

namespace OpenWeightLoss.Core;

public record Difference(string Key, string Computer, string Phone);
public record MergeResult(Plan? Plan, List<Difference> Conflicts, int Excluded = 0);

public static class SyncEngine
{
    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    // Also accepts the camel-case plan from the retired account service.
    public static Plan Read(string json, DateOnly today)
    {
        var p = JsonSerializer.Deserialize<Plan>(json, Options) ?? throw new ArgumentException("Missing plan.");
        if (p.Goal == null || p.Goal.Start < new DateOnly(1900,1,1) || p.Goal.Start > today ||
            p.Id == Guid.Empty || p.Version == Guid.Empty || p.Entries == null || p.Deleted == null ||
            p.Revisions == null || p.LastReview > today || p.LastReview < p.Goal.Start)
            throw new ArgumentException("Invalid plan or device date.");
        var check = Planner.Create(new(p.Goal, true));
        var ids = new HashSet<Guid>(p.Deleted);
        foreach (var entry in p.Entries)
        {
            if (entry == null || entry.Id == Guid.Empty || !ids.Add(entry.Id) ||
                (entry.Weight == null && entry.Calories == null && entry.Activity == null))
                throw new ArgumentException("Missing or duplicate entry.");
            if (entry.HealthKind != null && !(entry.HealthKind switch
            {
                "Meal" => entry.Calories.HasValue && entry.Weight == null && entry.Activity == null,
                "Weight" => entry.Weight.HasValue && entry.Calories == null && entry.Activity == null,
                "Total" or "Active" => entry.DurationMinutes.HasValue && entry.Calories == null && entry.Weight == null,
                _ => false
            })) throw new ArgumentException("Invalid Health Connect entry.");
            check.Entries.Clear();
            Planner.Record(check, entry, today);
        }
        foreach (var r in p.Revisions)
        {
            if (r == null || r.Path is not { Length: 1 or 2 } || !Enum.IsDefined(r.Strategy) ||
                r.Date < check.Current.Date.AddDays(7) || r.Date > today)
                throw new ArgumentException("Invalid weekly review.");
            DateOnly start = r.Date;
            double? weight = null;
            foreach (var s in r.Path)
            {
                if (s == null || s.Start != start || s.Weight > 700 || weight.HasValue && s.Weight != weight ||
                    s.Target > s.Weight || s.Target < p.Goal.Target || s.Days is <= 0 or > Planner.Horizon)
                    throw new ArgumentException("Invalid schedule.");
                start = s.End;
                weight = s.Target;
            }
            if (weight != p.Goal.Target || Planner.Assess(p.Goal, r).TrackingOnly)
                throw new ArgumentException("Invalid schedule correction.");
            check.Revisions.Add(r);
        }
        if (p.Revisions.Count > 0 && (p.LastReview == null || p.LastReview < p.Current.Date))
            throw new ArgumentException("Missing review date.");
        p.Pending = null;
        return p;
    }

    static bool SameSchedule(Plan a, Plan b) => a.Goal == b.Goal && a.LastReview == b.LastReview &&
        a.Revisions.Count == b.Revisions.Count && a.Revisions.Zip(b.Revisions).All(pair =>
            pair.First.Date == pair.Second.Date && pair.First.Strategy == pair.Second.Strategy &&
            pair.First.Path.SequenceEqual(pair.Second.Path));

    public static string Summary(Plan p) =>
        $"{p.Entries.Count} entries · {p.Goal.Weight:g} → {p.Goal.Target:g} kg · {p.Goal.Start:MMM d, yyyy} – {p.Current.Finish:MMM d, yyyy} · {p.Goal.Strategy} · {p.Revisions.Count} revisions";

    static string Describe(Entry? e) => e == null ? "Deleted" :
        string.Join(" · ", new[] { $"{e.Date:MMM d, yyyy} {e.Time:HH:mm}", e.Label,
            e.Weight is double w ? $"{w:g} kg" : null, e.Calories is int c ? $"{c} kcal" : null,
            e.DurationMinutes is int minutes ? $"{minutes} min · {e.TotalBurned} kcal {(e.HealthKind == "Active" ? "active" : "total")}" : null,
            e.Activity is int a ? $"{a} extra kcal" : null }.Where(x => !string.IsNullOrEmpty(x)));

    // The browser is the coordinator. Choices are valid only for the two versions shown.
    public static MergeResult Merge(Plan? baseline, Plan? computer, Plan? phone, DateOnly today,
        string mode = "", IReadOnlyDictionary<string,string>? choices = null)
    {
        List<Difference> conflicts = [];
        bool PickPhone(string key, string left, string right)
        {
            var pick = choices?.GetValueOrDefault(key);
            if (pick is not ("computer" or "phone")) conflicts.Add(new(key, left, right));
            return pick == "phone";
        }
        if (computer == null && phone == null) return new(null, conflicts);
        bool first = computer != null && phone != null &&
            (baseline == null || baseline.Id != computer.Id || baseline.Id != phone.Id);
        if (first && mode == "") return new(null, [new("plan", Summary(computer!), Summary(phone!))]);
        var source = computer ?? phone!;
        if (first && mode is "phone" or "combine-phone") source = phone!;
        var merge = computer != null && phone != null && (!first || mode is "combine-phone" or "combine-computer");
        if (merge && !first && !SameSchedule(computer!,phone!) &&
            (SameSchedule(computer!,baseline!) || (!SameSchedule(phone!,baseline!) &&
             PickPhone("schedule", Summary(computer!), Summary(phone!))))) source = phone!;
        var result = new Plan { Id = source.Id, Goal = source.Goal, Revisions = [..source.Revisions],
            LastReview = source.LastReview, Deleted = [..source.Deleted] };
        int excluded = 0;
        if (!merge) result.Entries.AddRange(source.Entries);
        else
        {
            var before = first ? [] : baseline!.Entries.ToDictionary(e => e.Id);
            var left = computer!.Entries.ToDictionary(e => e.Id);
            var right = phone!.Entries.ToDictionary(e => e.Id);
            result.Deleted.UnionWith(computer.Deleted);
            result.Deleted.UnionWith(phone.Deleted);
            foreach (var id in left.Keys.Union(right.Keys).Union(before.Keys))
            {
                var old = before.GetValueOrDefault(id);
                var a = left.GetValueOrDefault(id);
                var b = right.GetValueOrDefault(id);
                Entry? chosen;
                if (a == b) chosen = a;
                else if (a == old && !computer.Deleted.Contains(id)) chosen = b;
                else if (b == old && !phone.Deleted.Contains(id)) chosen = a;
                else chosen = PickPhone(id.ToString(), Describe(a), Describe(b)) ? b : a;
                if (chosen == null) result.Deleted.Add(id);
                else if (chosen.Date < result.Goal.Start) excluded++;
                else
                {
                    result.Deleted.Remove(id);
                    result.Entries.Add(chosen);
                }
            }
        }
        Adjustments.Review(result, today);
        return new(result, conflicts, excluded);
    }
}
