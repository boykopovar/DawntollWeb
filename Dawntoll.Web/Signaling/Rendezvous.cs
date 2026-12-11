using Dawntoll.Core.Multiplayer;
using Dawntoll.Core.Networking;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.SignalR;
using Dawntoll.Signaling;

namespace Dawntoll.Web.Signaling;

public sealed class Rendezvous(CrewLobby lobby, SignalRoute route, Guid crew, int captain, Action<string> status, Action<string?> resourceSource, bool publishCrew) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private CrewCheckpoint? _saved;
    public void Start(CrewCheckpoint? checkpoint)
    {
        _saved = checkpoint;
        _loop = RunAsync(_stop.Token);
    }

    private async Task RunAsync(CancellationToken token)
    {
        var delay = 1;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (route.HostKey == null && lobby.GuestOnline)
                    {
                        _saved ??= CrewLobby.Load(lobby.Save());
                        delay = 1;
                        await Task.Delay(750, token);
                        continue;
                    }
                    await using var socket = new HubLink(route.Endpoint);
                    using var connect = CancellationTokenSource.CreateLinkedTokenSource(token);
                    connect.CancelAfter(TimeSpan.FromSeconds(15));
                    await socket.Hub.StartAsync(connect.Token);
                    var available = false;
                    try { available = await socket.Hub.InvokeAsync<bool>(nameof(ICrewHub.HasResources), connect.Token); }
                    catch (HubException) { }
                    resourceSource(available ? new Uri(new UriBuilder(route.Endpoint)
                    {
                        Scheme = route.Endpoint.StartsWith("wss:", StringComparison.OrdinalIgnoreCase) ? "https" : "http"
                    }.Uri, "resources/").AbsoluteUri : null);
                    if (route.HostKey != null) await HostAsync(socket, token);
                    else await GuestAsync(socket, token);
                    delay = 1;
                }
                catch (ConnectionException error) when (error.Code is "GAME_STARTED" or "RETURN_UNKNOWN" or "CREW_FULL" or "ORIGINAL_CREW_REQUIRED")
                {
                    status(error.ToString());
                    return;
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    status(error is ConnectionException known ? known.ToString() : "Связь с сервером подключения прервана. Повторяем попытку.");
                    await Task.Delay(TimeSpan.FromSeconds(delay), token);
                    delay = Math.Min(8, delay * 2);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    private async Task HostAsync(HubLink socket, CancellationToken token)
    {
        await socket.Hub.InvokeAsync(nameof(ICrewHub.RegisterHost), route.HostKey, token);
        status("Сервер подключения на связи. Передайте одну ссылку всем гостям.");
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(token);
        var listing = publishCrew ? PublishListingAsync(socket, connected.Token) : Task.CompletedTask;
        var pending = new Dictionary<Guid, Task>();
        try
        {
            while (true)
            {
                var msg = await socket.ReadAsync(token);
                try
                {
                    if (msg.Kind == SignalEventKind.Join)
                    {
                        pending.Add(msg.Peer, PrepareOfferAsync(socket, msg, connected.Token));
                    }
                    else if (msg.Kind == SignalEventKind.Answer && pending.ContainsKey(msg.Peer))
                    {
                        await pending[msg.Peer];
                        var answer = msg.Data ?? "";
                        var seats = CrewLobby.Read(SignalCodec.Decode(answer, "answer")).Seats;
                        if (seats.Length != 1 || seats[0].Seat != msg.Peer) throw new ConnectionException("SESSION_MISMATCH", "Ответ другого участника.");
                        await lobby.AcceptAsync(answer);
                        await socket.Hub.InvokeAsync(nameof(ICrewHub.Accept), msg.Peer, token);
                    }
                    else if (msg.Kind == SignalEventKind.Gone && pending.Remove(msg.Peer, out var preparation))
                    {
                        await lobby.CancelPendingAsync(msg.Peer);
                        await preparation;
                    }
                }
                catch (HubException error) when (error.Message.Contains("UNKNOWN_PEER", StringComparison.Ordinal)) { }
                catch (ConnectionException error) { await RejectAsync(socket, msg.Peer, error.Code, token); }
            }
        }
        finally
        {
            connected.Cancel();
            foreach (var id in pending.Keys) await lobby.CancelPendingAsync(id);
            await Task.WhenAll(pending.Values);
            try { await listing; } catch (OperationCanceledException) when (connected.IsCancellationRequested) { }
        }
    }

    private async Task PublishListingAsync(HubLink socket, CancellationToken token)
    {
        int[]? previous = null;
        bool wasOpen = false;
        while (!token.IsCancellationRequested)
        {
            var members = lobby.Members.Select(member => member.Name).ToArray();
            var open = lobby.CanInvite;
            if (previous == null || !members.SequenceEqual(previous) || open != wasOpen)
            {
                await socket.Hub.InvokeAsync(nameof(ICrewHub.PublishCrew), crew, captain, members, lobby.Capacity, open, token);
                previous = members;
                wasOpen = open;
            }
            await Task.Delay(1000, token);
        }
    }

    private async Task PrepareOfferAsync(HubLink socket, SignalEvent request, CancellationToken token)
    {
        try
        {
            if (request.Name == 0 && lobby.Started) throw new ConnectionException("GAME_STARTED", "Игра уже началась.");
            var offer = request.Name == 0 ? await lobby.InviteAsync(request.Peer) : await lobby.ReturnInviteAsync(request.Name, request.Peer);
            await socket.Hub.InvokeAsync(nameof(ICrewHub.Offer), request.Peer, offer, token);
        }
        catch (ConnectionException error)
        {
            await RejectAsync(socket, request.Peer, error.Code, token);
        }
        catch (HubException error) when (error.Message.Contains("UNKNOWN_PEER", StringComparison.Ordinal)) { }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    private static async Task RejectAsync(HubLink socket, Guid peer, string code, CancellationToken token)
    {
        try { await socket.Hub.InvokeAsync(nameof(ICrewHub.Reject), peer, code, token); }
        catch (HubException error) when (error.Message.Contains("UNKNOWN_PEER", StringComparison.Ordinal)) { }
    }

    private async Task GuestAsync(HubLink socket, CancellationToken token)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
        attempt.CancelAfter(TimeSpan.FromSeconds(110));
        var cancel = attempt.Token;
        await socket.Hub.InvokeAsync(nameof(ICrewHub.JoinRoom), route.Room, _saved?.Name ?? 0, cancel);
        var offer = await ResponseAsync(socket, SignalEventKind.Offer, cancel);
        var envelope = SignalCodec.Decode(offer.Data ?? "", "offer");
        if (envelope.SessionId != crew.ToString() || envelope.CallsignId != captain)
            throw new ConnectionException("SESSION_MISMATCH", "Сервер вернул приглашение другого экипажа.");
        var answer = await lobby.JoinAsync(offer.Data!, _saved, route);
        cancel.ThrowIfCancellationRequested();
        await socket.Hub.InvokeAsync(nameof(ICrewHub.Answer), answer, cancel);
        await ResponseAsync(socket, SignalEventKind.Accepted, cancel);
        while (!lobby.GuestOnline) await Task.Delay(150, cancel);
        _saved = CrewLobby.Load(lobby.Save());
    }

    private static async Task<SignalEvent> ResponseAsync(HubLink socket, SignalEventKind kind, CancellationToken token)
    {
        var msg = await socket.ReadAsync(token);
        if (msg.Kind == kind) return msg;
        var code = msg.Kind == SignalEventKind.Rejected ? msg.Data : null;
        throw new ConnectionException(code ?? "SERVER_UNAVAILABLE", code switch
        {
            "GAME_STARTED" => "Игра уже началась.",
            "ORIGINAL_CREW_REQUIRED" => "Продолжить рейс могут только участники прежнего экипажа. Откройте приглашение в браузере с сохранением этого мира.",
            "CREW_FULL" => "Все места экипажа заняты.",
            "RETURN_UNKNOWN" => "Хост не нашёл прежнее место.",
            _ => "Хост пока недоступен. Повторяем подключение."
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_loop != null) await _loop;
        _stop.Dispose();
    }
}
