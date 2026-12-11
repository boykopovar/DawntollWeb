using Dawntoll.Core.Multiplayer;
using Dawntoll.Signaling;
using Dawntoll.Web;
using Dawntoll.Web.Browser;
using Dawntoll.Web.Signaling;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddScoped<BrowserBridge>();
using var http = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) };
var mode = ServerModes.Parse(await http.GetStringAsync(ServerModes.ClientPath));
builder.Services.AddSingleton(new SiteConnection(mode));
builder.Services.AddScoped(provider => new CrewLobby(() => new BrowserPeerTransport(provider.GetRequiredService<BrowserBridge>(), mode == ServerMode.Game)));
await builder.Build().RunAsync();
