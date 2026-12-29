using System.Security.Claims;
using System.Text.Json;
using OpenWeightLoss.Core;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddDbContext<Store>(options =>
{
    if (builder.Configuration.GetConnectionString("Postgres") is { Length: > 0 } connection)
        options.UseNpgsql(connection);
    else
        options.UseSqlite(builder.Configuration.GetConnectionString("Local") ?? "Data Source=openweightloss.db");
});
builder.Services.AddIdentity<IdentityUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 10;
    options.Password.RequireDigit = options.Password.RequireLowercase =
        options.Password.RequireUppercase = options.Password.RequireNonAlphanumeric = false;
    options.User.RequireUniqueEmail = true;
}).AddEntityFrameworkStores<Store>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Events.OnSigningIn = context =>
    {
        if (context.Request.Headers.Origin == "https://appassets.androidplatform.net" && context.Request.IsHttps)
        {
            context.CookieOptions.SameSite = SameSiteMode.None;
            context.CookieOptions.Secure = true;
        }
        return Task.CompletedTask;
    };
    options.Cookie.HttpOnly = true;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = 401;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddCors(o => o.AddDefaultPolicy(policy => policy
    .WithOrigins("https://appassets.androidplatform.net").AllowCredentials()
    .WithMethods("GET", "POST").WithHeaders("Content-Type", "X-OpenWeightLoss")));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<Store>().Database.EnsureCreatedAsync();

app.UseBlazorFrameworkFiles();
app.UseStaticFiles();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.Use(async (ctx, next) =>
{
    if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(); return; }
    ctx.Response.Headers.CacheControl = "no-store";
    // The custom header requires a preflight outside the web app and bundled Android client.
    if (ctx.Request.Method != "GET" && ctx.Request.Headers["X-OpenWeightLoss"] != "1")
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    try { await next(); }
    catch (ArgumentException ex) { await Results.BadRequest(ex.Message).ExecuteAsync(ctx); }
    catch (DbUpdateConcurrencyException) { await Results.Conflict("A newer version is available. Refresh your plan.").ExecuteAsync(ctx); }
    catch (PlanConflict ex) { await Results.Conflict(ex.Message).ExecuteAsync(ctx); }
});

var api = app.MapGroup("/api");
api.MapPost("/register", async (Credentials input, UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn) =>
{
    var email = input.Email?.Trim();
    if (string.IsNullOrWhiteSpace(email) || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)
        || string.IsNullOrEmpty(input.Password) || input.Password.Length > 256)
        return Results.BadRequest("Enter a valid email and password.");
    var user = new IdentityUser { UserName = email, Email = email };
    var result = await users.CreateAsync(user, input.Password);
    if (!result.Succeeded) return Results.BadRequest(result.Errors.First().Description);
    await signIn.SignInAsync(user, isPersistent: true);
    return Results.Ok();
});
api.MapPost("/login", async (Credentials input, SignInManager<IdentityUser> signIn) =>
{
    if (string.IsNullOrWhiteSpace(input.Email) || string.IsNullOrEmpty(input.Password)) return Results.BadRequest("Enter your email and password.");
    var result = await signIn.PasswordSignInAsync(input.Email.Trim(), input.Password, true, true);
    return result.Succeeded ? Results.Ok() : Results.BadRequest("Check your email and password, or try again later.");
});
api.MapPost("/logout", async (SignInManager<IdentityUser> signIn) => await signIn.SignOutAsync()).RequireAuthorization();

api.MapGet("/session", async (ClaimsPrincipal user, Store db, DateOnly today) =>
{
    CheckDay(today);
    if (user.Identity?.IsAuthenticated != true) return new Session(null, null);
    var row = await db.Plans.FindAsync(UserId(user));
    if (row == null) return new Session(user.Identity.Name, null);
    var plan = row.Read();
    var before = plan.LastReview;
    var pending = plan.Pending;
    Adjustments.Review(plan, today);
    if (plan.LastReview != before || pending?.Revision.Date != plan.Pending?.Revision.Date)
    {
        plan.Version = Guid.NewGuid();
        row.Write(plan);
        await db.SaveChangesAsync();
    }
    return new Session(user.Identity.Name, plan);
});
api.MapPost("/preview", (Goal goal) => Planner.Assess(goal));
api.MapPost("/plan", async (ClaimsPrincipal user, Store db, CreatePlan request) =>
{
    if (request.Goal == null) return Results.BadRequest("Enter a goal.");
    CheckDay(request.Goal.Start);
    var plan = Planner.Create(request);
    var id = UserId(user);
    if (await db.Plans.FindAsync(id) != null) return Results.Conflict("You already have a plan. Refresh to see it.");
    var row = new SavedPlan { UserId = id };
    row.Write(plan);
    db.Add(row);
    await db.SaveChangesAsync();
    return Results.Ok(plan);
}).RequireAuthorization();
api.MapPost("/plan/import", async (ClaimsPrincipal user, Store db, DateOnly today, Plan input) =>
{
    CheckDay(today);
    if (input.Goal == null || input.Goal.Start > today || input.Goal.Start < new DateOnly(1900,1,1) || input.Entries == null || input.Revisions == null)
        return Results.BadRequest("Invalid local plan.");
    var plan = Planner.Create(new(input.Goal, true));
    plan.Entries.Clear();
    foreach (var e in input.Entries)
    {
        if (e == null) return Results.BadRequest("Missing entry.");
        Planner.Record(plan,e,today);
    }
    foreach (var revision in input.Revisions)
    {
        if (revision == null || revision.Path is not { Length: > 0 and <= 2 } || revision.Path.Any(s => s == null) || revision.Date > today ||
            revision.Date < plan.Current.Date.AddDays(7) || revision.Date != revision.Path[0].Start ||
            revision.Path[^1].Target != plan.Goal.Target || !Enum.IsDefined(revision.Strategy))
            return Results.BadRequest("Invalid schedule revision.");
        var start = revision.Date;
        double weight = revision.Path[0].Weight;
        foreach (var segment in revision.Path)
        {
            if (segment.Start != start || segment.Weight != weight || segment.Weight > 700 ||
                segment.Target > weight || segment.Target < plan.Goal.Target || segment.Days is <= 0 or > Planner.Horizon)
                return Results.BadRequest("Invalid schedule segment.");
            start = segment.End;
            weight = segment.Target;
        }
        if (Planner.Assess(plan.Goal, revision).TrackingOnly) return Results.BadRequest("Invalid correction.");
        plan.Revisions.Add(revision);
    }
    plan.LastReview = input.LastReview <= today ? input.LastReview : null;
    Adjustments.Review(plan, today);
    var id = UserId(user);
    if (await db.Plans.FindAsync(id) != null) return Results.Conflict("Account already has a plan. Refresh to view it.");
    var row = new SavedPlan { UserId = id };
    row.Write(plan);
    db.Add(row);
    await db.SaveChangesAsync();
    return Results.Ok(plan);
}).RequireAuthorization();
api.MapPost("/plan/edit", async (ClaimsPrincipal user, Store db, DateOnly today, Edit edit) =>
{
    CheckDay(today);
    var row = await db.Plans.FindAsync(UserId(user)) ?? throw new ArgumentException("Create a plan first.");
    var plan = row.Read();
    try { Adjustments.Apply(plan, edit, today); }
    catch (InvalidOperationException ex) { throw new PlanConflict(ex.Message); }
    row.Write(plan);
    await db.SaveChangesAsync();
    return plan;
}).RequireAuthorization();
api.MapGet("/plan/adjustments", async (ClaimsPrincipal user, Store db, DateOnly today, Strategy strategy) =>
{
    CheckDay(today);
    var row = await db.Plans.FindAsync(UserId(user)) ?? throw new ArgumentException("Create a plan first.");
    return Results.Ok(Adjustments.Preview(row.Read(), today, strategy));
}).RequireAuthorization();
app.MapFallbackToFile("index.html");
app.Run();

static string UserId(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier)!;
static void CheckDay(DateOnly date)
{
    if (Math.Abs(date.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber) > 1)
        throw new ArgumentException("Check your device date and refresh.");
}

class PlanConflict(string message) : Exception(message);
public class Store(DbContextOptions<Store> options) : IdentityDbContext<IdentityUser>(options)
{
    public DbSet<SavedPlan> Plans => Set<SavedPlan>();
}

public class SavedPlan
{
    [System.ComponentModel.DataAnnotations.Key]
    public required string UserId { get; set; }
    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid Version { get; set; }
    public string Document { get; set; } = "";
    public Plan Read() => JsonSerializer.Deserialize<Plan>(Document)!;
    public void Write(Plan plan)
    {
        Version = plan.Version;
        Document = JsonSerializer.Serialize(plan);
    }
}

public partial class Program;
