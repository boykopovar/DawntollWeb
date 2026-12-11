using Dawntoll.Core.Multiplayer;
using Dawntoll.Web;
using Dawntoll.Web.Browser;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddScoped<BrowserBridge>();
var relayOnly = bool.TryParse(builder.Configuration["RelayOnly"], out var enabled) && enabled;
builder.Services.AddScoped(provider => new CrewLobby(() => new BrowserPeerTransport(provider.GetRequiredService<BrowserBridge>(), relayOnly)));
await builder.Build().RunAsync();
