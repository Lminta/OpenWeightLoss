using System.Text.Json;
using Microsoft.JSInterop;
using OpenWeightLoss.Core;

namespace OpenWeightLoss.Web;

public partial class App
{
    public sealed record LinkState(string Status, string Detail, bool Paired, bool Backup,
        string Last, string Qr, string Code, string Origin, string Address, bool ShareHealth = false);
    LinkState sync = new("Sync devices","",false,false,"","","","","");
    string ip = "", mode = "";
    bool forget, confirmMerge;
    Plan? restorePlan, ancestor, computer, phone;
    MergeResult? proposal;
    readonly Dictionary<string,string> picks = [];

    [JSInvokable]
    public void SyncStatus(LinkState state)
    {
        if (sync.Address != state.Address) ip = state.Address;
        sync = state;
        StateHasChanged();
    }

    [JSInvokable]
    public string ValidateBackup(string json)
    {
        var saved = SyncEngine.Read(json,today);
        Adjustments.Review(saved,today);
        return JsonSerializer.Serialize(saved);
    }

    [JSInvokable]
    public void PreviewRestore(string json)
    {
        try
        {
            restorePlan = SyncEngine.Read(json,today);
            Adjustments.Review(restorePlan,today);
            restorePlan.Version = Guid.NewGuid();
            error = "";
        }
        catch (Exception) { error = "This is not a valid OpenWeightLoss backup. Check your device date."; }
        StateHasChanged();
    }

    Task Restore() => Run(async () =>
    {
        await CallJs("openweightloss.sync.restore",JsonSerializer.Serialize(restorePlan));
        local = restorePlan;
        Display(local);
        restorePlan = null;
        ClearReview();
        Close();
        message = "Backup restored. Pair devices again when ready.";
    });

    [JSInvokable]
    public bool CanMerge() => ready && (popup is "" or "Sync devices") && !forget && restorePlan == null;

    [JSInvokable]
    public bool AllowIncoming(string json)
    {
        if (busy || !CanMerge()) return false;
        var candidate = SyncEngine.Read(json,today);
        Adjustments.Review(candidate,today);
        return JsonSerializer.Serialize(candidate) == json;
    }

    [JSInvokable]
    public void Received(string json)
    {
        local = JsonSerializer.Deserialize<Plan>(json);
        Display(local);
        ClearReview();
        StateHasChanged();
    }

    void ClearReview()
    {
        picks.Clear();
        proposal = null;
        ancestor = computer = phone = null;
        mode = "";
        confirmMerge = false;
    }

    [JSInvokable]
    public string? Propose(string baseline, string left, string right)
    {
        Plan? Parse(string json) => json == "" ? null : SyncEngine.Read(json,today);
        var a = Parse(baseline);
        var b = Parse(left);
        var c = Parse(right);
        if (b?.Version != computer?.Version || c?.Version != phone?.Version || a?.Version != ancestor?.Version)
        {
            ClearReview();
            (ancestor, computer, phone) = (a,b,c);
        }
        var result = SyncEngine.Merge(a,b,c,today,mode,picks);
        if (result.Conflicts.Count > 0 || proposal != null && !confirmMerge)
        {
            proposal = result;
            StateHasChanged();
            return null;
        }
        return JsonSerializer.Serialize(result.Plan);
    }

    void PreviewMerge(string choice)
    {
        mode = choice;
        picks.Clear();
        proposal = SyncEngine.Merge(ancestor,computer,phone,today,mode);
    }

    Task SyncAction(string action, params object?[] args) => Run(async () =>
    {
        await CallJs("openweightloss.sync."+action,args);
        if (action == "forget") { ClearReview(); forget = false; ip = ""; }
    });
    Task ApplyMerge()
    {
        confirmMerge = true;
        return SyncAction("syncNow");
    }
}
