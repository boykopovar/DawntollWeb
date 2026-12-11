using Dawntoll.Signaling;
using Microsoft.AspNetCore.SignalR;

namespace Dawntoll.Signal;

public sealed class CrewHub(RoomDirectory rooms, ResourcePack resources) : Hub<ICrewClient>, ICrewHub
{
    private sealed record Seat(SignalRoom Room, string Key, Guid Peer, CancellationTokenSource? Deadline = null);
    private Seat? Current => Context.Items.TryGetValue(typeof(Seat), out var value) ? value as Seat : null;

    public Task<bool> HasResources() => Task.FromResult(resources.Available);

    private void CheckEntry(string key)
    {
        if (Current != null || key is not { Length: 64 } || !key.All(char.IsAsciiHexDigit)) throw new HubException("INVALID_ROOM");
    }

    public Task RegisterHost(string key)
    {
        CheckEntry(key);
        var roomId = RoomKey.PublicId(key);
        Context.Items[typeof(Seat)] = new Seat(rooms.Open(roomId, Context.ConnectionId), roomId, Guid.Empty);
        return Task.CompletedTask;
    }

    public Task PublishCrew(Guid crew, int captain, int[] members, int capacity, bool open)
    {
        if (Current is not { Peer: var peer } seat || peer != Guid.Empty || seat.Room.Host != Context.ConnectionId)
            throw new HubException("HOST_REQUIRED");
        if (crew == Guid.Empty || capacity is < 2 or > 6 || members == null || members.Length > capacity
            || !members.Contains(captain) || members.Any(id => id <= 0))
            throw new HubException("INVALID_CREW");
        seat.Room.Listing = new(seat.Key, crew, captain, members, capacity, open && members.Length < capacity);
        return Task.CompletedTask;
    }

    public async Task JoinRoom(string room, int name)
    {
        CheckEntry(room);
        var target = rooms.Find(room);
        if (target == null) { await Clients.Caller.Rejected("SERVER_UNAVAILABLE"); return; }
        var peer = target.Join(Context.ConnectionId);
        var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        deadline.Token.Register(Context.Abort);
        Context.Items[typeof(Seat)] = new Seat(target, room, peer, deadline);
        await Clients.Client(target.Host).GuestJoined(peer, name);
    }

    private ICrewClient Guest(Guid peer)
    {
        var seat = Current;
        if (seat == null || seat.Peer != Guid.Empty || seat.Room.Guest(peer) is not { } id) throw new HubException("UNKNOWN_PEER");
        return Clients.Client(id);
    }

    public Task Offer(Guid peer, string offer) => Guest(peer).OfferReceived(offer);
    public Task Accept(Guid peer) => Guest(peer).Accepted();
    public Task Reject(Guid peer, string code) => Guest(peer).Rejected(code);
    public Task Answer(string answer)
    {
        var seat = Current;
        if (seat == null || seat.Peer == Guid.Empty || seat.Room.Guest(seat.Peer) != Context.ConnectionId) throw new HubException("UNKNOWN_PEER");
        return Clients.Client(seat.Room.Host).AnswerReceived(seat.Peer, answer);
    }

    public override async Task OnDisconnectedAsync(Exception? error)
    {
        if (Current is { } seat)
        {
            if (seat.Peer == Guid.Empty)
            {
                rooms.Close(seat.Key, seat.Room);
                await Clients.Clients(seat.Room.Close()).Rejected("SERVER_UNAVAILABLE");
            }
            else
            {
                seat.Deadline?.Dispose();
                seat.Room.Leave(seat.Peer);
                await Clients.Client(seat.Room.Host).GuestLeft(seat.Peer);
            }
        }
        await base.OnDisconnectedAsync(error);
    }
}
