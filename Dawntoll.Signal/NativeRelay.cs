using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Dawntoll.Signal;

internal sealed class NativeRelay : IDisposable
{
    private readonly Process _turn;
    private readonly string _config;

    private NativeRelay(Process turn, string config) => (_turn, _config) = (turn, config);

    public static NativeRelay? Start(WebApplicationBuilder builder)
    {
        if (builder.Configuration["PublicIp"] is not { } value) return null;
        if (!OperatingSystem.IsLinux() || !IPAddress.TryParse(value, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("--PublicIp requires a Linux host and its public IPv4 address.");

        var root = AppContext.BaseDirectory;
        var state = Directory.CreateDirectory(Path.Combine(root, "state"), UnixFileMode.UserRead |
            UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var secretPath = Path.Combine(state.FullName, "secret");
        if (!File.Exists(secretPath))
        {
            var temp = Path.Combine(state.FullName, Guid.NewGuid().ToString("N"));
            File.WriteAllText(temp, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
            try { File.Move(temp, secretPath); }
            catch (IOException) when (File.Exists(secretPath)) { File.Delete(temp); }
        }
        var secret = File.ReadAllText(secretPath).Trim();
        if (secret.Length != 64 || !secret.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid TURN state/secret");
        var config = Path.Combine(state.FullName, $"turn-{Environment.ProcessId}.conf");
        File.WriteAllLines(config, [
            $"static-auth-secret={secret}", "use-auth-secret", "fingerprint", $"realm={address}",
            $"listening-ip={address}", $"relay-ip={address}", "min-port=49160", "max-port=49259",
            "no-tls", "no-dtls", "no-cli", "no-multicast-peers", "no-tcp-relay",
            "denied-peer-ip=0.0.0.0-255.255.255.255", $"allowed-peer-ip={address}",
            "denied-peer-ip=::-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff",
            "log-file=stdout", $"pidfile={Path.Combine(state.FullName, "turn.pid")}"
        ]);
        try
        {
            var turn = Process.Start(new ProcessStartInfo("turnserver") { ArgumentList = { "-c", config } })
                ?? throw new InvalidOperationException("Cannot start coturn.");
            builder.Configuration["TurnSecret"] = secret;
            builder.Configuration["TurnDomain"] = address.ToString();
            if (builder.Configuration["urls"] == null) builder.WebHost.UseUrls("http://127.0.0.1:8080");
            return new NativeRelay(turn, config);
        }
        catch { File.Delete(config); throw; }
    }

    public async Task WatchAsync(WebApplication app)
    {
        try { await _turn.WaitForExitAsync(app.Lifetime.ApplicationStopping); }
        catch (OperationCanceledException) { return; }
        app.Logger.LogError("coturn exited with code {Code}", _turn.ExitCode);
        Environment.ExitCode = 1;
        app.Lifetime.StopApplication();
    }

    public void Dispose()
    {
        if (!_turn.HasExited) { _turn.Kill(); _turn.WaitForExit(); }
        _turn.Dispose();
        File.Delete(_config);
    }
}
