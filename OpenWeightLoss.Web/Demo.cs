using OpenWeightLoss.Core;

namespace OpenWeightLoss.Web;

public static class Demo
{
    public static Plan Build(DateOnly today)
    {
        var goal = new Goal(32, Sex.Female, 170, 86, 72, today.AddDays(-70), today.AddDays(106), 1.6, Strategy.Remaining);
        var plan = Planner.Create(new(goal, false));
        var rng = new Random(102);
        for (int i = 1; i <= 70; i++)
        {
            var date = goal.Start.AddDays(i);
            double kg = plan.Original.At(date) + .24 * Math.Sin(i * .7) + (rng.NextDouble() - .55) * .55;
            plan.Entries.Add(new(date, i == 70 ? 79.8 : Math.Round(kg, 1), null, null, "Morning weigh-in", new(7, 30)));
            if (i < 70)
            {
                plan.Entries.Add(new(date, null, rng.Next(1560, 2030), null, "Meals", new(19, 10)));
                if (i % 3 == 0) plan.Entries.Add(new(date, null, null, rng.Next(90, 250), "Evening walk", new(20, 30)));
            }
        }
        plan.Entries.Add(new(today, null, 425, null, "Breakfast", new(8, 15)));
        plan.Entries.Add(new(today, null, null, 180, "Morning walk", new(9, 0)));
        plan.Entries.Add(new(today, null, 620, null, "Lunch", new(12, 45)));
        plan.Entries.Add(new(today, null, 195, null, "Afternoon snack", new(15, 30)));
        return plan;
    }
}
