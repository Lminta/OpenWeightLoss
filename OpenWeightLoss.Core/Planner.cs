namespace OpenWeightLoss.Core;

public static class Planner
{
    public const double KcalPerKg = 7700;
    public const int Horizon = 3653;
    public const double MinimumIntake = 1200;

    public static double Resting(Goal g, double kg) =>
        10 * kg + 6.25 * g.Height - 5 * g.Age + (g.Sex == Sex.Male ? 5 : -161);

    public static double Maintenance(Goal g, double kg) => Resting(g, kg) * g.Activity;
    public static double NextWeight(double kg, double expenditure, double intake) =>
        kg - (expenditure - intake) / KcalPerKg;

    public static void Validate(Goal g)
    {
        if (g.Age is < 18 or > 120) throw new ArgumentException("This planner is for adults aged 18–120.");
        if (!Enum.IsDefined(g.Sex) || !Enum.IsDefined(g.Strategy) || g.Activity is not (1.4 or 1.6 or 1.8 or 2.0))
            throw new ArgumentException("Choose a listed activity level, sex and adjustment strategy.");
        if (g.Height is < 100 or > 250 || g.Weight is < 25 or > 600 || g.Target < 25 ||
            !double.IsFinite(g.Height + g.Weight + g.Target))
            throw new ArgumentException("Check your height in cm and weights in kg.");
        if (g.Target >= g.Weight) throw new ArgumentException("Goal weight must be below starting weight.");
        if (g.Target / Math.Pow(g.Height / 100, 2) < 18.5)
            throw new ArgumentException("This goal is below a BMI of 18.5. Choose a higher weight or speak with a clinician.");
        if (g.Finish <= g.Start || g.Finish.DayNumber - g.Start.DayNumber > Horizon)
            throw new ArgumentException("Choose a future goal date within ten years.");
    }

    // For a constant ratio, intake is linear in weight. Its minimum is at one of the two ends.
    static double Intake(Goal g, Segment segment, double kg) =>
        Maintenance(g, kg) - kg * (1 - segment.Ratio) * KcalPerKg;

    static double Lowest(Goal g, Segment s) =>
        Math.Min(Intake(g, s, s.Weight), Intake(g, s, s.Target / s.Ratio));

    static bool Rapid(Segment segment) => 1 - Math.Pow(segment.Ratio, 7) > .02 + 1e-12;
    static bool Feasible(Goal g, Segment s) => !Rapid(s) && Lowest(g, s) >= MinimumIntake + 1;
    static int Rounded(double value) => (int)Math.Round(value);
    public static DateOnly? Earliest(Goal g, DateOnly start, double weight)
    {
        int left = 1, right = Horizon;
        bool Fits(int days) => Feasible(g, new(start, weight, start.AddDays(days), g.Target));
        if (!Fits(right)) return null;
        while (left < right)
        {
            int middle = (left + right) / 2;
            if (Fits(middle)) right = middle;
            else left = middle + 1;
        }
        return start.AddDays(left);
    }

    public static Assessment Assess(Goal g, Revision? revision = null)
    {
        Validate(g);
        revision ??= new Plan { Goal = g }.Original;
        var first = revision.Path[0];
        var minimum = revision.Path.Min(s => Lowest(g, s));
        var rapid = revision.Path.Any(Rapid);
        var low = minimum < MinimumIntake + 1;
        double fraction = 1 - Math.Pow(first.Ratio, 7);
        return new(first.Weight * fraction, fraction * 100, Rounded(Maintenance(g, first.Weight)),
            rapid || low ? null : Rounded(Intake(g, first, first.Weight)),
            minimum <= 0, rapid, low, rapid || low ? Earliest(g, first.Start, first.Weight) : null);
    }

    public static Plan Create(CreatePlan input)
    {
        var check = Assess(input.Goal);
        if (check.Impossible) throw new ArgumentException("Required deficit reaches or exceeds estimated expenditure. Choose a later date.");
        if (check.TrackingOnly && !input.Acknowledged)
            throw new ArgumentException("Acknowledge the warning to continue in tracking-only mode.");
        var g = input.Goal;
        return new() { Goal = g, Entries = [new(g.Start, g.Weight, null)] };
    }

    public static Entry AdjustActivity(Plan plan, Entry entry, int total, int minutes, bool activeOnly = false)
    {
        if (minutes is < 1 or > 1440 || total is < 0 or > 20000)
            throw new ArgumentException("Enter 1–1,440 minutes and 0–20,000 kcal.");
        var kg = entry.Weight ?? plan.Entries
            .Where(e => e.Id != entry.Id && e.Weight.HasValue &&
                (e.Date < entry.Date || e.Date == entry.Date && e.Time <= entry.Time))
            .MaxBy(e => (e.Date, e.Time))?.Weight ?? plan.Goal.Weight;
        var daily = Maintenance(plan.Goal, kg);
        if (activeOnly) daily -= Resting(plan.Goal, kg);
        var usual = Rounded(daily * minutes / 1440);
        return entry with { Activity = Math.Max(0, total - usual), TotalBurned = total, DurationMinutes = minutes };
    }

    public static void Record(Plan plan, Entry entry, DateOnly today)
    {
        if (entry.Date > today || entry.Date < plan.Goal.Start)
            throw new ArgumentException("Choose a date between plan start and today.");
        if (entry.Weight is < 25 or > 600 || entry.Calories is < 0 or > 50000 || entry.Activity is < 0 or > 20000 || entry.Label?.Length > 80 ||
            entry.Weight is double kg && !double.IsFinite(kg))
            throw new ArgumentException("Check your weight (25–600 kg) and calories (0–50,000).");
        if ((entry.DurationMinutes != null || entry.TotalBurned != null) &&
            (entry.DurationMinutes is not (>= 1 and <= 1440) || entry.TotalBurned is not (>= 0 and <= 20000) ||
             entry.Activity == null || entry.Activity > entry.TotalBurned))
            throw new ArgumentException("Check activity duration and calories burned.");
        plan.Entries.RemoveAll(e => e.Id == entry.Id);
        if (entry.Weight != null || entry.Calories != null || entry.Activity != null)
        {
            plan.Deleted.Remove(entry.Id);
            plan.Entries.Add(entry);
        }
        else plan.Deleted.Add(entry.Id);
    }

    public static IEnumerable<Entry> Totals(Plan plan) =>
        plan.Entries.GroupBy(e => e.Date).Select(group => new Entry(group.Key,
            group.OrderBy(e => e.Time).LastOrDefault(e => e.Weight != null)?.Weight,
            group.Any(e => e.Calories != null) ? group.Sum(e => e.Calories) : null,
            group.Any(e => e.Activity != null) ? group.Sum(e => e.Activity) : null));

    public static List<Day> Series(Plan plan, DateOnly today)
    {
        var g = plan.Goal;
        var entries = Totals(plan).ToDictionary(e => e.Date);
        var original = plan.Original;
        var end = new[] { today, g.Finish, plan.Current.Finish }.Max();
        var result = new List<Day>();
        var weights = new Queue<(DateOnly Date, double Kg)>();
        double theoretical = g.Weight;
        Revision revision = original;
        int next = 0;
        bool tracking = Assess(g).TrackingOnly;
        bool loggedFood = false;
        for (var d = g.Start; d <= end; d = d.AddDays(1))
        {
            if (next < plan.Revisions.Count && plan.Revisions[next].Date == d)
            {
                revision = plan.Revisions[next++];
                tracking = Assess(g, revision).TrackingOnly;
            }
            var entry = entries.GetValueOrDefault(d);
            while (weights.TryPeek(out var old) && old.Date < d.AddDays(-6)) weights.Dequeue();
            if (entry?.Weight is double kg) weights.Enqueue((d, kg));
            double scheduled = revision.At(d);
            double deficit = (scheduled - revision.At(d.AddDays(1))) * KcalPerKg;
            int? budget = tracking || d >= revision.Finish ? null : Rounded(Maintenance(g, scheduled) - deficit);
            result.Add(new(d, original.At(d), scheduled, entry?.Weight, entry?.Calories,
                d <= today && weights.Count > 0 ? weights.Average(w => w.Kg) : null,
                d <= today && (loggedFood || entry?.Calories != null) ? theoretical : null, budget, entry?.Activity));
            // A food log replaces that day's assumed deficit. It never changes recorded weight.
            if (entry?.Calories is int eaten)
            {
                loggedFood = true;
                theoretical = NextWeight(theoretical, Maintenance(g, theoretical), eaten);
            }
            else theoretical -= deficit / KcalPerKg;
            if (entry?.Activity is int extra)
            {
                loggedFood = true;
                theoretical -= extra / KcalPerKg;
            }
        }
        return result;
    }
}
