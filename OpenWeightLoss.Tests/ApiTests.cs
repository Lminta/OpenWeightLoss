using System.Net;
using System.Net.Http.Json;
using OpenWeightLoss.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Xunit;

public class ApiTests
{
    [Fact]
    public async Task SeparateDevicesShareOnlyTheirAccountsAndRejectStaleEdits()
    {
        var path = Path.Combine(Path.GetTempPath(), $"openweightloss-{Guid.NewGuid()}.db");
        using var server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:Postgres", "").UseSetting("ConnectionStrings:Local", $"Data Source={path};Pooling=False"));
        using var browser = server.CreateClient();
        using var phone = server.CreateClient();
        using var other = server.CreateClient();
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var login = new Credentials("member@example.test","testing-only-password");
        var query = $"?today={day:yyyy-MM-dd}";
        Assert.Equal(HttpStatusCode.Forbidden,(await browser.PostAsJsonAsync("/api/register",login)).StatusCode);
        foreach(var client in new[] { browser, phone, other }) client.DefaultRequestHeaders.Add("X-OpenWeightLoss","1");
        (await browser.PostAsJsonAsync("/api/register",login)).EnsureSuccessStatusCode();
        (await phone.PostAsJsonAsync("/api/login",login)).EnsureSuccessStatusCode();
        var g = new Goal(32,Sex.Female,170,85,75,day,day.AddDays(160),1.6,Strategy.Date);
        var initial = Planner.Create(new(g,false));
        var saved = await browser.PostAsJsonAsync("/api/plan/import"+query,initial);
        var plan = (await saved.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<Plan>())!;
        var edit = new Edit(plan.Version,Entry:new(day,null,465));
        (await phone.PostAsJsonAsync("/api/plan/edit"+query,edit)).EnsureSuccessStatusCode();
        var loaded = await browser.GetFromJsonAsync<Session>("/api/session"+query);
        Assert.Equal(465,loaded!.Plan!.Entries.Last().Calories);
        Assert.Equal(HttpStatusCode.Conflict,(await browser.PostAsJsonAsync("/api/plan/edit"+query,edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await other.PostAsJsonAsync("/api/plan/edit"+query,edit)).StatusCode);
        (await other.PostAsJsonAsync("/api/register",login with { Email = "second@example.test" })).EnsureSuccessStatusCode();
        Assert.Null((await other.GetFromJsonAsync<Session>("/api/session"+query))!.Plan);
        (await other.PostAsJsonAsync("/api/plan",new CreatePlan(g,false))).EnsureSuccessStatusCode();
        Assert.Single((await other.GetFromJsonAsync<Session>("/api/session"+query))!.Plan!.Entries);
        File.Delete(path);
    }
}
