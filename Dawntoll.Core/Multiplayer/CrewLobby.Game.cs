using Dawntoll.Core.Simulation.Game;
using Dawntoll.Core.Simulation;
namespace Dawntoll.Core.Multiplayer;

public sealed partial class CrewLobby
{
    public RailwayGame? Game { get; private set; }
    public event Action? WorldChanged;

    public Task OrderAsync(PlayerOrder order)
    {
        if (!Started || Game == null || Game.State.Departed) return Task.CompletedTask;
        if (_host) Game.Input(LocalName.Id, order);
        else if (_uplink?.Transport.IsOpen == true) return SendPacketAsync(_uplink, new("order", Order: order));
        return Task.CompletedTask;
    }

    public Task NameDogAsync(DogNaming order)
    {
        if (!Started || Game is not { State.Departed: false } game) return Task.CompletedTask;
        if (_host) game.NameDog(LocalName.Id, order);
        else if (_uplink?.Transport.IsOpen == true) return SendPacketAsync(_uplink, new("dog-name", DogName: order));
        return Task.CompletedTask;
    }

    public async Task TickAsync()
    {
        if (!_host || !Started || Game == null || Game.State.Voyage.Phase == Simulation.Voyages.VoyagePhase.Lost) return;
        foreach (var seat in _seats.Values.Where(s => s.Admitted && Game.State.Tick - s.LastOrderTick == 16))
        {
            var player = Game.State.Players.FirstOrDefault(p => p.Id == seat.Name);
            if (player != null) Game.Input(seat.Name, new(0, 0, player.Heading, Game.State.Life?.Drone.Pilot == seat.Name, false));
        }
        var game = Game;
        var voyage = game.State.Voyage;
        if (_seats.Values.Any(seat => seat.Admitted && seat.Transport.IsOpen))
            await BroadcastAsync(new("delta", Delta: game.Step()));
        else
            game.AdvanceLocal();

        if (game.State.Voyage != voyage && Game == game) CheckpointChanged?.Invoke();
        WorldChanged?.Invoke();
    }
}
