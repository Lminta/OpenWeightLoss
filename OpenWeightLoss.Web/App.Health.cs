using System.Text.Json;
using Microsoft.JSInterop;
using OpenWeightLoss.Core;

namespace OpenWeightLoss.Web;

public partial class App
{
    sealed record HealthOptions
    {
        public bool Weight { get; set; }
        public bool Meal { get; set; }
        public bool Workout { get; set; }
        public bool SendWeight { get; set; }
        public bool SendMeal { get; set; }
        public bool Automatic { get; set; } = true;
        public bool Enabled => Weight || Meal || Workout || SendWeight || SendMeal;
    }
    sealed record HealthReply(DateOnly From,string[] Read,HealthSample[] Samples,bool Denied,int Sent);
    bool healthAvailable;
    HealthOptions health = new(), options = new();
    string healthMessage = "";
    Guid healthPlan;

    async Task<string?> HealthCall(string method, params object[] args)
    {
        try { return await Js.InvokeAsync<string?>("openweightloss.health."+method,args); }
        catch (JSException) { throw new InvalidOperationException("Health Connect is unavailable. Try reopening the app."); }
    }

    async Task LoadHealth()
    {
        if (demo || !healthAvailable || healthPlan == plan.Id) return;
        var raw = await HealthCall("load",plan.Id.ToString()) ?? "";
        health = raw == "" ? new() : JsonSerializer.Deserialize<HealthOptions>(raw)!;
        healthPlan = plan.Id;
        healthMessage = "";
    }

    [JSInvokable]
    public async Task RefreshHealth()
    {
        if (!ready || demo || busy || !healthAvailable || !CanMerge()) return;
        await LoadHealth();
        if (health.Enabled && health.Automatic)
        {
            await Run(() => ExchangeHealth(false));
            StateHasChanged();
        }
    }

    Task OpenHealth() => Run(async () =>
    {
        await LoadHealth();
        options = health with {};
        Open("Health Connect");
    });

    Task ConfigureHealth(bool disconnect = false) => Run(async () =>
    {
        var next = disconnect ? new HealthOptions() : options with {};
        await CallJs("openweightloss.health.save",plan.Id.ToString(),JsonSerializer.Serialize(next));
        health = next;
        options = next with {};
        if (disconnect) healthMessage = "Sync disabled. Existing entries remain. Manage Android permissions below.";
        else await ExchangeHealth(true);
    });

    async Task ExchangeHealth(bool ask)
    {
        var source = plan;
        var payload = new {
            options = health, start = source.Goal.Start,
            entries = source.Entries.Where(e => e.HealthKind == null && (health.SendWeight || health.SendMeal))
                .Select(e => new { e.Id, e.Date, e.Time, Weight = health.SendWeight ? e.Weight : null,
                    Calories = health.SendMeal ? e.Calories : null }),
            deleted = source.Deleted
        };
        healthMessage = "Syncing with Health Connect…";
        StateHasChanged();
        var raw = await HealthCall("exchange",JsonSerializer.Serialize(payload),ask);
        if (raw == null || plan != source)
        {
            healthMessage = "Could not complete sync. Check Health Connect permissions and try again.";
            return;
        }
        var reply = JsonSerializer.Deserialize<HealthReply>(raw)!;
        var updated = JsonSerializer.Deserialize<Plan>(JsonSerializer.Serialize(source))!;
        var changes = HealthSync.Import(updated,new(reply.From,reply.Read,reply.Samples),today);
        if (changes.Changed)
        {
            await SaveLocal(updated,true);
            Display(updated);
        }
        healthMessage = $"{DateTime.Now:HH:mm} · {changes.Added} added · {changes.Updated} updated · {changes.Removed} removed · {reply.Sent} exported.";
        if (changes.Skipped > 0) healthMessage += $" Skipped {changes.Skipped} unsupported or overlapping records.";
        if (reply.Denied) healthMessage += " Some permissions are missing. Only allowed data was synced.";
    }
}
