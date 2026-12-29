namespace OpenWeightLoss.Core;

// Times identify the actual interval, while Date and Time are local logbook values.
public record HealthSample(Guid Id, string Kind, string Source, DateOnly Date, TimeOnly Time,
    long Start, long End, double Value, string? Label);
public record HealthBatch(DateOnly From, string[] Read, HealthSample[] Samples);
public record HealthResult(int Added, int Updated, int Removed, int Skipped)
{
    public bool Changed => Added + Updated + Removed > 0;
}

public static class HealthSync
{
    public static HealthResult Import(Plan plan, HealthBatch batch, DateOnly today)
    {
        int added = 0, updated = 0, removed = 0, skipped = 0;
        var start = batch.From > plan.Goal.Start ? batch.From : plan.Goal.Start;
        var original = plan.Entries.ToDictionary(e => e.Id);
        var seen = new HashSet<Guid>();
        var samples = batch.Samples.Where(s => s.Date >= start && s.Date <= today && s.Id != Guid.Empty)
            .OrderBy(s => s.Start).ThenBy(s => s.Id).ToList();
        bool Enabled(string type) => batch.Read.Contains(type);
        void Save(Entry e)
        {
            if (!seen.Add(e.Id) || plan.Deleted.Contains(e.Id)) return;
            var old = original.GetValueOrDefault(e.Id);
            if (old == e || old != null && old.HealthKind == null) return;
            Planner.Record(plan,e,today);
            if (old == null) added++; else updated++;
        }

        foreach (var s in samples.Where(s => s.Kind is "Weight" or "Meal" && Enabled(s.Kind)))
        {
            bool weight = s.Kind == "Weight";
            if (!double.IsFinite(s.Value) || (weight ? s.Value is < 25 or > 600 : s.Value is < 0 or > 50000))
            {
                seen.Add(s.Id);
                skipped++;
                continue;
            }
            var label = s.Label is {Length: > 0 and <= 80} ? s.Label : weight ? "Weigh-in" : "Meal";
            var e = new Entry(s.Date,weight ? s.Value : null,weight ? null : (int)Math.Round(s.Value),
                Label:label,Time:s.Time) { Id=s.Id,HealthKind=s.Kind };
            Save(e);
        }

        if (Enabled("Workout"))
        {
            var energy = samples.Where(s => s.Kind is "Active" or "Total" && s.End > s.Start &&
                s.Value > 0 && double.IsFinite(s.Value)).ToLookup(s => (s.Source,s.Kind));
            long lastEnd = long.MinValue;
            foreach (var session in samples.Where(s => s.Kind == "Workout"))
            {
                var minutes = (int)Math.Round((session.End - session.Start) / 60000d);
                if (minutes is < 1 or > 1440 || session.Start < lastEnd || plan.Deleted.Contains(session.Id))
                {
                    skipped++;
                    continue;
                }
                // Only use energy from the same provider, contained in this workout.
                // Prefer a total over active calories and never add both.
                var total = Burned(energy[(session.Source,"Total")],session);
                var active = total == null;
                var kcal = total ?? Burned(energy[(session.Source,"Active")],session);
                if (kcal == null)
                {
                    seen.Add(session.Id);
                    skipped++;
                    continue;
                }
                var label = session.Label is {Length: > 0 and <= 80} ? session.Label : "Workout";
                var e = new Entry(session.Date,null,null,Label:label,Time:session.Time)
                    { Id=session.Id,HealthKind=active ? "Active" : "Total" };
                Save(Planner.AdjustActivity(plan,e,kcal.Value,minutes,active));
                lastEnd = session.End;
            }
        }
        // Only reconcile a fully read category inside this import window.
        foreach (var old in original.Values)
        {
            if (old.HealthKind == null || old.Date < start || old.Date > today || seen.Contains(old.Id) ||
                !Enabled(old.HealthKind is "Active" or "Total" ? "Workout" : old.HealthKind)) continue;
            plan.Entries.Remove(old);
            removed++;
        }
        var result = new HealthResult(added,updated,removed,skipped);
        if (result.Changed)
        {
            Adjustments.Review(plan,today);
            plan.Version = Guid.NewGuid();
        }
        return result;
    }

    static int? Burned(IEnumerable<HealthSample> records, HealthSample session)
    {
        long end = session.Start;
        double sum = 0;
        foreach (var r in records.Where(r => r.Start >= session.Start && r.End <= session.End)
                     .OrderBy(r => r.Start).ThenByDescending(r => r.End))
        {
            if (r.Start < end) continue;
            sum += r.Value;
            end = r.End;
        }
        return sum is >= 0.5 and <= 20000 ? (int)Math.Round(sum) : null;
    }
}
