using Dawntoll.Signal;

var builder = WebApplication.CreateBuilder(args);
using var native = NativeRelay.Start(builder);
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
var secret = builder.Configuration["TurnSecretFile"] is { } path
    ? File.ReadAllText(path).Trim()
    : builder.Configuration["TurnSecret"];
if (!string.IsNullOrEmpty(secret))
{
    var domain = builder.Configuration["TurnDomain"] ?? throw new InvalidOperationException("Missing TurnDomain");
    app.MapGet("/crews", (HttpContext context, RoomDirectory directory) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return directory.PublicCrews();
    });
    app.UseDefaultFiles();
    app.UseStaticFiles(new StaticFileOptions { ServeUnknownFileTypes = true });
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
