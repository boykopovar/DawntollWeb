using System.Collections.Concurrent;
using Dawntoll.Signaling;
using Microsoft.AspNetCore.SignalR;

namespace Dawntoll.Signal;

public sealed class RoomDirectory
{
    private readonly ConcurrentDictionary<string, SignalRoom> _rooms = [];

    public SignalRoom Open(string key, string connection)
    {
        var room = new SignalRoom(connection);
        if (!_rooms.TryAdd(key, room)) throw new HubException("ROOM_BUSY");
        return room;
    }

    public PublicCrew[] PublicCrews() => _rooms.Values.Select(room => room.Listing).OfType<PublicCrew>().ToArray();
    public SignalRoom? Find(string key) => _rooms.GetValueOrDefault(key);
    public void Close(string key, SignalRoom room) => _rooms.TryRemove(new KeyValuePair<string, SignalRoom>(key, room));
}

public sealed class SignalRoom(string host)
{
    public volatile PublicCrew? Listing;
    public string Host { get; } = host;
    private readonly Dictionary<Guid, string> _guests = [];
    private bool _closed;

    public Guid Join(string connection)
    {
        lock (_guests)
        {
            if (_closed || _guests.Count >= 10) throw new HubException("ROOM_BUSY");
            var peer = Guid.NewGuid();
            _guests.Add(peer, connection);
            return peer;
        }
    }

    public string? Guest(Guid peer) { lock (_guests) return _guests.GetValueOrDefault(peer); }
    public void Leave(Guid peer) { lock (_guests) _guests.Remove(peer); }
    public string[] Close()
    {
        lock (_guests)
        {
            _closed = true;
            var guests = _guests.Values.ToArray();
            _guests.Clear();
            return guests;
        }
    }
}
