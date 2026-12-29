namespace OpenWeightLoss.Core;

public static class Adjustments
{
    // Matching dates avoids bias when users only weigh in on certain days.
    // Median error prevents a single anomalous reading from triggering a correction.
    public static double? Gap(Plan plan, DateOnly today)
    {
        var gaps = Planner.Totals(plan).Where(e => e.Weight != null && e.Date <= today && e.Date > today.AddDays(-7))
            .Select(e => e.Weight!.Value - plan.AsOf(e.Date).At(e.Date)).Order().ToArray();
        return gaps.Length < 3 ? null : (gaps[(gaps.Length - 1) / 2] + gaps[gaps.Length / 2]) / 2;
    }

    public static Proposal? Preview(Plan plan, DateOnly today, Strategy strategy)
    {
        var goal = plan.Goal;
        var current = plan.Current;
        if (Gap(plan, today) is not double gap) return null;
        var trend = current.At(today) + gap;
        if (Math.Abs(gap) < .0025 * trend || trend <= goal.Target) return null;

        Revision Remaining(DateOnly finish) => new(today, Strategy.Remaining, [new(today, trend, finish, goal.Target)]);
        var reason = gap > 0 ? "Your weekly trend is above plan." : "Your weekly trend is below plan.";
        bool fits = current.Finish > today && !Planner.Assess(goal, Remaining(current.Finish)).TrackingOnly;
        if (strategy == Strategy.Week && fits)
        {
            var join = today.AddDays(Math.Min(7, current.Finish.DayNumber - today.DayNumber));
            // When far ahead, hold at maintenance until the original curve catches up.
            while (join < current.Finish && current.At(join) > trend) join = join.AddDays(1);
            var path = new List<Segment> { new(today, trend, join, current.At(join)) };
            foreach (var s in current.Path.Where(s => s.End > join))
                path.Add(s.Start < join ? new(join, current.At(join), s.End, s.Target) : s);
            var week = new Revision(today, strategy, path.ToArray());
            if (!Planner.Assess(goal, week).TrackingOnly) return new(week, reason);
            reason += " A seven-day correction exceeds the limits. Spread the change over the remaining plan instead.";
        }
        if (fits && strategy != Strategy.Date) return new(Remaining(current.Finish), reason);
        if (Planner.Earliest(goal, today, trend) is not DateOnly earliest) return null;
        var ratio = current.Path.Last().Ratio;
        var days = ratio is > 0 and < 1 ? Math.Ceiling(Math.Log(goal.Target / trend) / Math.Log(ratio)) : Planner.Horizon;
        var finish = today.AddDays((int)Math.Clamp(days, 1, Planner.Horizon));
        if (finish < earliest) finish = earliest;
        if (!fits) reason += " The current date is no longer feasible within the limits.";
        if (finish == current.Finish) return null;
        return new(new(today, Strategy.Date, [new(today, trend, finish, goal.Target)]), reason);
    }

    public static void Review(Plan plan, DateOnly today)
    {
        if (today < (plan.LastReview ?? plan.Goal.Start).AddDays(7)) return;
        if (Gap(plan, today) == null)
        {
            plan.Pending = null;
            return;
        }
        var proposed = Preview(plan, today, plan.Goal.Strategy);
        plan.Pending = null;
        if (proposed == null)
        {
            plan.LastReview = today;
            return;
        }
        if (proposed.Revision.Finish != plan.Current.Finish || proposed.Revision.Strategy != plan.Goal.Strategy)
        {
            plan.Pending = proposed;
            return;
        }
        plan.Revisions.Add(proposed.Revision);
        plan.LastReview = today;
    }

    public static void Apply(Plan plan, Edit edit, DateOnly today)
    {
        if (edit.Version != plan.Version) throw new InvalidOperationException("Refresh to load changes from your other device.");
        if (edit.Entry != null) Planner.Record(plan, edit.Entry, today);
        else if (edit.Strategy is Strategy strategy && Enum.IsDefined(strategy))
            plan.Goal = plan.Goal with { Strategy = strategy };
        else if (edit.Accept is bool accept && plan.Pending != null)
        {
            if (accept)
            {
                var updated = Preview(plan, today, plan.Goal.Strategy);
                if (updated == null || updated.Revision.Date != plan.Pending.Revision.Date ||
                    updated.Revision.Finish != plan.Pending.Revision.Finish)
                    throw new InvalidOperationException("Refresh to review the latest proposal.");
                plan.Revisions.Add(updated.Revision);
            }
            plan.LastReview = today;
            plan.Pending = null;
        }
        else throw new ArgumentException("Choose a valid change.");
        Review(plan, today);
        plan.Version = Guid.NewGuid();
    }
}
