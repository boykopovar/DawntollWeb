using Dawntoll.Core.Simulation.Game;
using Dawntoll.Core.Networking;
using Dawntoll.Core.Simulation;
using System.Text.Json;

namespace Dawntoll.Core.Multiplayer;

public sealed partial class CrewLobby
{
    private async Task ReceiveAsync(Seat seat, string data)
    {
        if (data.Length > (seat == _uplink ? 16000000 : 24000)) return;
        CrewPacket? packet;
        try { packet = JsonSerializer.Deserialize(data, WireJsonContext.Default.CrewPacket); }
        catch (JsonException) { return; }
        if (packet == null) return;
        if (seat.Admitted && packet.Kind == "ping")
        {
            await SendPacketAsync(seat, new("pong", Id: packet.Id));
            return;
        }
        if (seat.Admitted && packet.Kind == "pong" && seat.Ping != null && packet.Id == seat.Ping)
        {
            seat.Ping = null;
            if (_host && _members.TryGetValue(seat.Name, out var member))
            {
                var elapsed = (int)Math.Clamp(Environment.TickCount64 - seat.SentAt, 0, int.MaxValue);
                if (member.PingMs != elapsed)
                {
                    _members[seat.Name] = member with { PingMs = elapsed };
                    await PublishRosterAsync();
                }
            }
            if (seat.Interrupted)
            {
                seat.Interrupted = false;
                StateChanged?.Invoke("connected");
            }
            return;
        }
        if (_host)
        {
            if (seat.Admitted && packet.Kind == "leave")
            {
                if (!Started && !GatheringOriginalCrew) _passes.Remove(seat.Name);
                await LostAsync(_seats.Single(p => p.Value == seat).Key, seat, new("MEMBER_LEFT", $"{Callsign.Get(seat.Name).Name} покинул экипаж."));
                CheckpointChanged?.Invoke();
                return;
            }
            if (!seat.Admitted && seat.ReturnName != 0 && packet.Kind == "proof")
                await CompleteReturnAsync(seat, packet.Text);
            if (!seat.Admitted) return;
            if (Started && packet.Kind == "regions" && Game != null && packet.Regions is { Length: > 0 } regions &&
                regions.Length <= (Game.State.Supplies.Length + 3) / 4)
                await SendPacketAsync(seat, new("repair", Supplies: Game.State.Supplies.Where(s => regions.Contains(s.Id / 4)).ToArray(), Tick: Game.State.Tick));
            if (Started && packet.Kind == "order" && packet.Order != null && Game != null)
            {
                seat.LastOrderTick = Game.State.Tick;
                Game.Input(seat.Name, packet.Order);
            }
            if (Started && packet.Kind == "dog-name" && packet.DogName is { } dogName && Game is { State.Departed: false } game)
                game.NameDog(seat.Name, dogName);
            if (packet.Kind == "snapshot" && Started && Game != null) await SendPacketAsync(seat, new("world", Frame: Game.State, StartedAt: StartedAt));
            if (packet.Kind == "input") { _members[seat.Name] = _members[seat.Name] with { Gamepad = packet.Gamepad }; await PublishRosterAsync(); }
            if (packet.Kind == "chat" && ChatProtocol.IsValid(packet.Text)) await PublishChatAsync(seat.Name, packet.Text!);
            return;
        }
        if (packet.Kind == "prove" && _returning != null) await SendPacketAsync(seat, new("proof", Text: _returning.Passes[0].Secret));
        if (packet.Kind == "denied") Failed?.Invoke(new("RETURN_DENIED", "Хост отклонил данные возврата."));
        if (packet.Kind == "welcome" && _uplink == null && Callsign.IsValid(packet.Name))
        {
            _guestPass = packet.Text;
            LocalName = Callsign.Get(packet.Name);
            CheckpointChanged?.Invoke();
            _uplink = seat;
            seat.Admitted = true;
            foreach (var id in _seats.Where(p => p.Value != seat).Select(p => p.Key).ToArray()) await RemoveAsync(id);
            StateChanged?.Invoke("connected");
            await ReportInputAsync(_gamepad);
        }
        if (seat != _uplink) return;
        if (packet.Kind == "roster" && packet.Members is { Length: >= 1 and <= 6 } members && members.All(m => m != null && Callsign.IsValid(m.Name)))
        {
            _members.Clear();
            foreach (var member in members) _members[member.Name] = member;
            Changed?.Invoke();
        }
        if (packet.Kind == "chat" && ChatProtocol.IsValid(packet.Text) && packet.Id != null && (packet.Name == 0 || Callsign.IsValid(packet.Name))) Deliver(packet);
        if (packet.Kind == "world" && packet.Frame != null)
        {
            StartedAt = packet.StartedAt ?? StartedAt ?? DateTimeOffset.UtcNow;
            Game = new(packet.Frame);
            Started = true;
            CheckpointChanged?.Invoke();
            Changed?.Invoke();
        }
        if (packet.Kind == "repair" && Game != null && packet.Supplies != null)
        {
            if (Game.State.Tick == packet.Tick) Game.RepairRegions(packet.Supplies);
            else await SendPacketAsync(seat, new("snapshot"));
        }
        if (packet.Kind == "delta" && packet.Delta != null && Game != null)
        {
            var sequential = packet.Delta.Tick == Game.State.Tick + 1;
            if (!Game.Apply(packet.Delta))
            {
                var checks = RailwayGame.Checks(Game.State);
                if (sequential && Game.State.Tick == packet.Delta.Tick && packet.Delta.Checks?.Length == checks.Length)
                    await SendPacketAsync(seat, new("regions", Regions: Enumerable.Range(0, checks.Length).Where(i => checks[i] != packet.Delta.Checks[i]).ToArray()));
                else await SendPacketAsync(seat, new("snapshot"));
            }
            WorldChanged?.Invoke();
            if (packet.Delta.Voyage != null) CheckpointChanged?.Invoke();
        }
    }

    private static ConnectionException Error(string code, string message) => new(code, message);
    private Task SendPacketAsync(Seat seat, CrewPacket packet) => seat.Transport.SendAsync(JsonSerializer.Serialize(packet, WireJsonContext.Default.CrewPacket));
    private async Task BroadcastAsync(CrewPacket packet)
    {
        string? message = null;
        foreach (var seat in _seats.Values.Where(s => s.Admitted && s.Transport.IsOpen).ToArray())
        {
            message ??= JsonSerializer.Serialize(packet, WireJsonContext.Default.CrewPacket);
            try { await seat.Transport.SendAsync(message); }
            catch (ConnectionException failure) { Diagnostic?.Invoke(failure.Code); }
        }
    }

    private Task PublishRosterAsync()
    {
        Changed?.Invoke();
        return BroadcastAsync(new("roster", Members: Members.ToArray()));
    }

    public async Task ReportInputAsync(bool gamepad)
    {
        _gamepad = gamepad;
        if (_host) { _members[LocalName.Id] = new(LocalName.Id, gamepad, 0); await PublishRosterAsync(); }
        else if (_uplink?.Transport.IsOpen == true) await SendPacketAsync(_uplink, new("input", Gamepad: gamepad));
    }

    public Task SendAsync(string text)
    {
        if (!ChatProtocol.IsValid(text)) throw Error("MESSAGE_INVALID", "Введите от 1 до 1000 символов.");
        if (_host) return PublishChatAsync(LocalName.Id, text.Trim());
        if (_uplink == null) throw Error("CHANNEL_NOT_OPEN", "Канал закрыт.");
        return SendPacketAsync(_uplink, new("chat", Text: text.Trim()));
    }

    private Task PublishChatAsync(int name, string text)
    {
        var packet = new CrewPacket("chat", name, Text: text, Id: Guid.NewGuid().ToString());
        Deliver(packet);
        return BroadcastAsync(packet);
    }

    private void Deliver(CrewPacket packet) => MessageReceived?.Invoke(new(packet.Id!, packet.Text!, packet.Name == LocalName.Id, DateTimeOffset.Now, packet.Name == 0 ? "Экипаж" : Callsign.Get(packet.Name).Name));

    public Task StartAsync() => StartAsync(Random.Shared.Next());

    public async Task StartAsync(int seed)
    {
        if (!_host || Started) return;
        if (!CanStart) throw Error("CREW_INCOMPLETE", "Для продолжения нужен весь прежний экипаж.");
        Started = true;
        StartedAt ??= DateTimeOffset.UtcNow;
        foreach (var id in _seats.Where(pair => !pair.Value.Admitted).Select(pair => pair.Key).ToArray()) await RemoveAsync(id);
        if (Game == null)
        {
            foreach (var missing in _passes.Keys.Except(_members.Keys).ToArray()) _passes.Remove(missing);
            Game = new(_members.Keys, seed);
        }
        CheckpointChanged?.Invoke();
        await BroadcastAsync(new("world", Frame: Game.State, StartedAt: StartedAt));
        Changed?.Invoke();
    }

    public async Task ProbeAsync()
    {
        foreach (var pair in _seats.ToArray())
        {
            var seat = pair.Value;
            if (!seat.Admitted) continue;
            var now = Environment.TickCount64;
            if (seat.Ping != null && now - seat.SentAt <= 9000) continue;
            if (seat.Ping != null && !seat.Interrupted)
            {
                seat.Interrupted = true;
                if (_host && _members.TryGetValue(seat.Name, out var member))
                {
                    _members[seat.Name] = member with { PingMs = null };
                    await PublishRosterAsync();
                }
                Failed?.Invoke(new("PEER_UNRESPONSIVE", $"Нет ответа от {Callsign.Get(_host ? seat.Name : RemoteName!.Id).Name}. Ждём восстановления."));
                if (!_host) StateChanged?.Invoke("disconnected");
            }
            seat.Ping = Guid.NewGuid().ToString("N");
            seat.SentAt = now;
            if (seat.Transport.IsOpen)
            {
                try { await SendPacketAsync(seat, new("ping", Id: seat.Ping)); }
                catch (ConnectionException failure) { Diagnostic?.Invoke(failure.Code); }
            }
        }
    }

    private async Task LostAsync(Guid id, Seat seat, ConnectionFailure failure)
    {
        if (!_seats.TryGetValue(id, out var current) || current != seat) return;
        if (_uplink == seat) _uplink = null;
        if (Game is { } game)
            game.Input(seat.Name, new(0, 0, 0, game.State.Life?.Drone.Pilot == seat.Name, false));
        await RemoveAsync(id);
        if (_host && seat.Admitted) { _members.Remove(seat.Name); await PublishRosterAsync(); }
        if (!_host && _seats.Count == 0) StateChanged?.Invoke("failed");
        if (_host || _seats.Count == 0) Failed?.Invoke(failure);
        Changed?.Invoke();
    }

    public async Task CancelPendingAsync(Guid id)
    {
        if (_seats.TryGetValue(id, out var seat) && !seat.Admitted) await RemoveAsync(id);
    }

    private async Task RemoveAsync(Guid id)
    {
        if (_seats.Remove(id, out var seat)) await seat.Transport.DisposeAsync();
    }

    public async Task LeaveAsync()
    {
        if (!_host && _uplink?.Transport.IsOpen == true)
        {
            try { await SendPacketAsync(_uplink, new("leave")); }
            catch (ConnectionException failure) { Diagnostic?.Invoke(failure.Code); }
        }
        await ResetAsync();
    }

    public async Task ResetAsync()
    {
        Route = null;
        _guestPass = null;
        _returning = null;
        _passes.Clear();
        _crew = Guid.Empty;
        _uplink = null;
        _members.Clear();
        _host = Started = false;
        StartedAt = null;
        Game = null;
        RemoteName = null;
        foreach (var id in _seats.Keys.ToArray()) await RemoveAsync(id);
        StateChanged?.Invoke("idle");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await ResetAsync();
    }
}
