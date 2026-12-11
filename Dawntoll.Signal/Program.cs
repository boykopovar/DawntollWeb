using Dawntoll.Signal;
using Dawntoll.Signaling;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
var configuration = builder.Configuration;
var hasTurn = configuration["PublicIp"] != null || configuration["TurnSecretFile"] != null || configuration["TurnSecret"] != null;
var mode = ServerModes.Parse(configuration["Mode"] ?? (hasTurn ? "game" : "signal"));
if (mode == ServerMode.Static) throw new ArgumentException("--Mode must be signal or game.");
var hasSite = File.Exists(Path.Combine(builder.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"), "index.html"));
if (mode == ServerMode.Game && !hasSite)
    throw new InvalidOperationException("Game mode requires the published client in wwwroot next to Dawntoll.Signal or --webroot <directory>.");
using var native = mode == ServerMode.Game ? NativeRelay.Start(builder) : null;
builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 65536);
builder.Services.AddSingleton<RoomDirectory>();
var resources = new ResourcePack(builder.Configuration["resources"]);
builder.Services.AddSingleton(resources);
builder.Services.AddCors();
var app = builder.Build();
app.UseCors();
app.MapHub<CrewHub>("/signal");
if (resources.Available)
{
    var files = app.MapGroup("/resources").RequireCors(policy => policy.AllowAnyOrigin().WithMethods("GET", "HEAD"));
    files.MapGet("/catalog.json", () => resources.Files.ToArray());
    files.MapGet("/{slot}/{name}", (string slot, string name) => resources.Serve(slot, name));
}
if (hasSite)
{
    app.MapGet("/" + ServerModes.ClientPath, (HttpContext context) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(mode.ToString().ToLowerInvariant());
    });
    app.UseDefaultFiles();
    app.UseStaticFiles(new StaticFileOptions { ServeUnknownFileTypes = true });
}
if (mode == ServerMode.Game)
{
    var secret = configuration["TurnSecretFile"] is { } path ? File.ReadAllText(path).Trim() : configuration["TurnSecret"];
    if (string.IsNullOrWhiteSpace(secret))
        throw new InvalidOperationException("Game mode requires --PublicIp or TurnDomain and TurnSecretFile.");
    var domain = builder.Configuration["TurnDomain"] ?? throw new InvalidOperationException("Missing TurnDomain");
    app.MapGet("/crews", (HttpContext context, RoomDirectory directory) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return directory.PublicCrews();
    });
    app.MapGet("/turn/credentials", (HttpContext context) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        var username = $"{DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds()}:{Guid.NewGuid():N}";
        var password = System.Security.Cryptography.HMACSHA1.HashData(
            System.Text.Encoding.UTF8.GetBytes(secret), System.Text.Encoding.UTF8.GetBytes(username));
        return Results.Json(new { urls = new[] { $"turn:{domain}:3478?transport=udp", $"turn:{domain}:3478?transport=tcp" },
            username, credential = Convert.ToBase64String(password) });
    });
}
if (native != null) _ = native.WatchAsync(app);
app.Run();
