using System.Text.Json;
using OpenWeightLoss.Core;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace OpenWeightLoss.Web;

public partial class App
{
    [Inject] IJSRuntime Js { get; set; } = default!;
    Plan plan = null!;
    Plan? local;
    List<Day> days = [];
    DateOnly today;
    Day day = null!;
    string tab = "Overview", popup = "", error = "", message = "";
    bool demo, exploringDemo, busy, ready, android, renderChart, caloriesChart;
    bool showWelcome => demo && !exploringDemo;
    bool darkTheme;
    string Mode => darkTheme ? "dark" : "light";
    static readonly (string Id, string Name)[] Palettes =
    [
        ("tokyo", "Tokyo Night"), ("nord", "Nord"), ("solarized", "Solarized"),
        ("catppuccin", "Catppuccin"), ("gruvbox", "Gruvbox"), ("mint", "Mint")
    ];
    string palette = Palettes[0].Id;
    bool acknowledged, eligible, medicalWarningAccepted;
    bool showHistory => tab == "Logbook";
    int limit = 30;
    Entry draft = new(default, null, null);
    DateOnly logDate, finish;
    TimeOnly logTime;
    string? label;
    double? weight;
    int? food, activity, minutes;
    bool showMeal, showActivity;
    int? age;
    Sex sex;
    double? height, startWeight, goalWeight;
    double level = 1.6;
    Strategy strategy;
    Goal GoalInput => new(age ?? 0, sex, height ?? 0, startWeight ?? 0, goalWeight ?? 0, today, finish, level, strategy);
    Assessment? preview;
    string issue = "";
    const string GitHubUrl = "https://github.com/Lminta/OpenWeightLoss";
    static readonly string[] Tabs = ["Overview", "Logbook", "My plan"];
    static readonly string[] TabIcons = ["layout-dashboard", "notebook-pen", "target"];
    static readonly string[] Ranges = ["1W", "1M", "3M", "All"];
    static readonly string[] Strategies = ["Spread over the plan", "Rejoin in seven days", "Move the goal date"];
    static string Num(double n) => n.ToString("0.#");
    static string Kcal(int? n) => n?.ToString("N0") ?? "—";
    static string Time(TimeOnly t) => t.ToString("HH:mm");
    static string Date(DateOnly d) => d.ToString("MMM d, yyyy");
    static string DayLabel(DateOnly d, DateOnly now) => d == now ? "Today" : d == now.AddDays(-1) ? "Yesterday" : d.ToString("MMM d");
    double LastWeight => days.LastOrDefault(d => d.Weight.HasValue)?.Weight ?? plan.Goal.Weight;
    double Lost => plan.Goal.Weight - LastWeight;
    int Percent => (int)Math.Clamp(Math.Round(100 * Lost / (plan.Goal.Weight - plan.Goal.Target)), 0, 100);
    double? Gap => Adjustments.Gap(plan, today);
    bool GoalReached => day.Average <= plan.Goal.Target && Gap.HasValue;
    bool FastTrend => WeekDelta is double delta && delta < 0 && -delta > .02 * (day.Average - delta) &&
        Gap.HasValue && Adjustments.Gap(plan, today.AddDays(-7)).HasValue;
    double? WeekDelta => day.Average - days.FirstOrDefault(d => d.Date == today.AddDays(-7))?.Average;
    string Status => GoalReached ? "Goal reached" : today >= plan.Current.Finish ? "Review due" :
        Gap is not double diff ? "Building trend" : Math.Abs(diff) < LastWeight * .0025 ? "On track" : diff < 0 ? "Ahead of plan" : "Behind plan";
    int? Budget => GoalReached || FastTrend ? null : day.Budget;
    IEnumerable<Entry> Entries => plan.Entries.OrderByDescending(e => e.Date).ThenByDescending(e => e.Time);
    string StrategyName => Strategies[(int)plan.Goal.Strategy];
    string Sparkline
    {
        get
        {
            var values = days.Where(d => d.Date > today.AddDays(-21) && d.Weight != null).Select(d => d.Weight!.Value).ToArray();
            return string.Join(" ", values.Select((v, i) => FormattableString.Invariant(
                $"{i * 102d / Math.Max(1, values.Length - 1):0.#},{3 + 32 * (values.Max() - v) / Math.Max(.1, values.Max() - values.Min()):0.#}")));
        }
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var info = await Js.InvokeAsync<string[]>("openweightloss.init");
            today = DateOnly.ParseExact(info[0], "yyyy-MM-dd");
            android = info[1] == "apk";
            darkTheme = info[2] == "dark";
            if (Palettes.Any(p => p.Id == info[3])) palette = info[3];
            finish = today.AddDays(120);
            var json = await Js.InvokeAsync<string>("openweightloss.sync.start", DotNetObjectReference.Create(this));
            if (json != "") local = JsonSerializer.Deserialize<Plan>(json);
            await UseLocal();
            healthAvailable = android && await Js.InvokeAsync<bool>("openweightloss.health.available");
            await LoadHealth();
        }
        catch (Exception ex) { error = "Couldn't open your plan. " + ex.Message; }
    }

    async Task ToggleTheme()
    {
        darkTheme = !darkTheme;
        await CallJs("openweightloss.theme", Mode, palette);
    }

    async Task SelectPalette(string id)
    {
        palette = id;
        await CallJs("openweightloss.theme", Mode, palette);
    }

    async Task UseLocal()
    {
        if (local != null)
        {
            var last = local.LastReview;
            var pending = local.Pending;
            Adjustments.Review(local, today);
            if (last != local.LastReview || JsonSerializer.Serialize(local.Pending) != JsonSerializer.Serialize(pending))
            {
                var updated = JsonSerializer.Deserialize<Plan>(JsonSerializer.Serialize(local))!;
                updated.Version = Guid.NewGuid();
                await SaveLocal(updated);
            }
        }
        Display(local);
    }

    async Task SaveLocal(Plan updated, bool fromHealth = false)
    {
        await CallJs("openweightloss.sync.save", JsonSerializer.Serialize(updated), local?.Version.ToString() ?? "", fromHealth);
        local = updated;
    }

    void Display(Plan? data)
    {
        demo = data == null;
        plan = data ?? Demo.Build(today);
        days = Planner.Series(plan, today);
        day = days.First(d => d.Date == today);
        ready = true;
        renderChart = true;
    }

    async Task Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        error = message = "";
        try { await action(); }
        catch (Exception ex) { error = ex.Message; }
        finally { busy = false; }
    }

    void Navigate(string value)
    {
        tab = value;
        limit = 30;
        error = message = "";
        renderChart = true;
    }

    void ExploreDemo()
    {
        exploringDemo = true;
        Navigate("Overview");
    }

    void Open(string name)
    {
        popup = name;
        message = error = "";
        if (name == "Create plan")
        {
            eligible = medicalWarningAccepted = false;
            strategy = Strategy.Remaining;
            Preview();
        }
        if (name == "Settings") strategy = plan.Goal.Strategy;
    }

    void Close() { popup = error = ""; }
    void Log(Entry? entry = null, bool workout = false)
    {
        draft = entry ?? new(today, null, null, Time: TimeOnly.FromDateTime(DateTime.Now));
        logDate = draft.Date;
        logTime = draft.Time;
        label = draft.Label;
        weight = draft.Weight;
        food = draft.Calories;
        activity = draft.TotalBurned ?? draft.Activity;
        minutes = draft.DurationMinutes;
        showMeal = entry == null ? !workout : draft.Calories.HasValue;
        showActivity = entry == null ? workout : draft.Activity.HasValue;
        Open(draft.HealthKind != null ? "Imported entry" : entry != null ? "Edit entry" : workout ? "Log activity" : "Log meal");
    }

    void Preview()
    {
        preview = null;
        issue = "";
        acknowledged = false;
        if (age == null || height == null || startWeight == null || goalWeight == null) return;
        try { preview = Planner.Assess(GoalInput); }
        catch (ArgumentException ex) { issue = ex.Message; }
    }

    Task Create() => Run(async () =>
    {
        if (!eligible) throw new ApplicationException("Confirm eligibility before creating your plan.");
        if (!medicalWarningAccepted) throw new ApplicationException("Read and accept the medical warning before creating your plan.");
        var input = new CreatePlan(GoalInput, acknowledged);
        var created = Planner.Create(input);
        await SaveLocal(created);
        Close();
        Navigate("Overview");
        Display(created);
    });

    Entry LogEntry()
    {
        var entry = new Entry(logDate, weight, food, activity, label?.Trim(), logTime) { Id = draft.Id };
        if (minutes == null) return entry;
        if (activity == null) throw new ArgumentException("Enter total calories burned or clear the duration.");
        // Editing a note should not recalculate a past workout after a new weigh-in.
        if (draft.DurationMinutes == minutes && draft.TotalBurned == activity && draft.Date == logDate &&
            draft.Time == logTime && draft.Weight == weight)
            return entry with { Activity = draft.Activity, TotalBurned = activity, DurationMinutes = minutes };
        return Planner.AdjustActivity(plan, entry, activity.Value, minutes.Value);
    }

    Task SaveEntry(bool remove = false) => Change(new(plan.Version, Entry: remove ?
        new Entry(draft.Date, null, null) { Id = draft.Id } : LogEntry()));

    Task Change(Edit edit) => Run(async () =>
    {
        var updated = JsonSerializer.Deserialize<Plan>(JsonSerializer.Serialize(plan))!;
        Adjustments.Apply(updated, edit, today);
        if (!demo) await SaveLocal(updated);
        Close();
        var sample = demo;
        Display(updated);
        demo = sample;
        message = demo ? "Sample updated. Create a plan to save your own entries." : "Changes saved.";
    });

    async ValueTask CallJs(string name, params object?[] args)
    {
        try { await Js.InvokeVoidAsync(name, args); }
        catch (JSException ex) { throw new ApplicationException("Device operation failed. " + ex.Message, ex); }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        try { await RenderPage(); }
        catch (ApplicationException ex)
        {
            if (error == ex.Message) return;
            error = ex.Message;
            StateHasChanged();
        }
    }

    async Task RenderPage()
    {
        if (renderChart && ready && !showWelcome && tab != "Logbook")
        {
            renderChart = false;
            await CallJs("openweightloss.chart", days, caloriesChart, plan.Revisions.Count > 0,
                today, plan.Current.Finish, plan.Goal.Finish, FastTrend || GoalReached);
        }
        await CallJs("openweightloss.dialog", popup != "");
    }
}
