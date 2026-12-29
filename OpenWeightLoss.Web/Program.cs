using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using OpenWeightLoss.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
    DefaultRequestHeaders = { { "X-OpenWeightLoss", "1" } } });
await builder.Build().RunAsync();
