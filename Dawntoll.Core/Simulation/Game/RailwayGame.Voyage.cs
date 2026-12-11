using Dawntoll.Core.Simulation.Defense;
using Dawntoll.Core.World;
using Dawntoll.Core.Simulation.Voyages;
using System.Text.Json.Serialization;

using Dawntoll.Core.Simulation;

namespace Dawntoll.Core.Simulation.Game;

public sealed partial class RailwayGame
{
    public WorldDelta Step() => Advance(true)!;

    public void AdvanceLocal() => Advance(false);

    private WorldDelta? Advance(bool replicate)
    {
        var before = State;
        var voyage = before.Voyage;
        if (!voyage.Interactive)
        {
            var tick = before.Tick + (voyage.Phase == VoyagePhase.Lost ? 0 : 1);
            if (voyage.Phase == VoyagePhase.Boarding && tick - voyage.Since >= before.Players.Length * Voyage.BoardingTicks)
                voyage = voyage with { Phase = VoyagePhase.Travel, Since = tick };
            else if (voyage.Phase == VoyagePhase.Travel && tick - voyage.Since >= Voyage.TravelTicks)
                voyage = voyage with { Phase = VoyagePhase.Victory, Since = tick };
            else if (voyage.Phase == VoyagePhase.Victory && !voyage.FinalLevel && tick - voyage.Since >= Voyage.VictoryTicks)
            {
                voyage = new(voyage.Leg + 1, tick, VoyagePhase.Repair, tick);
                Arrive(voyage);
                return replicate ? new(tick, 0, false, [], [], [], null, Voyage: voyage) : null;
            }
            State = before with { Tick = tick, Voyage = voyage };
            return replicate ? new(tick, before.Repaired, State.Departed, [], [], [], null, Voyage: voyage != before.Voyage ? voyage : null) : null;
        }
        var delta = StepField(replicate);
        voyage = voyage.Evaluate(State);
        if (voyage.Phase == VoyagePhase.Hold && VoyagePopulation.Replenish(Map, State) && delta != null)
            delta = delta with { Walkers = State.Walkers.Except(before.Walkers).ToArray() };
        var departing = voyage.Cinematic;
        if (!voyage.Interactive)
        {
            if (State.Cannons is { } cannons)
            {
                var released = cannons.ToArray();
                RoofDefense.ReleaseOperators(released, State.Players, true);
                State = State with { Cannons = released };
                if (delta != null) delta = delta with { Cannons = released };
            }
            if (State.Defense is { Jobs.Length: > 0 } defense)
            {
                var finished = defense with { Jobs = [] };
                State = State with { Defense = finished };
                if (delta != null) delta = delta with { Defense = finished };
            }
            if (State.Players.Any(player => player.DressingReadyTick != 0))
            {
                var players = State.Players.Select(player => player with { DressingReadyTick = 0 }).ToArray();
                State = State with { Players = players };
                if (delta != null) delta = delta with { Players = players };
            }
            if (State.Life is { } life && (life.Drone.Pilot != 0 || life.Animals.Any(animal => animal.Watering != null)))
            {
                var docked = life with
                {
                    Drone = ValleyLife.Dock(life.Drone),
                    Animals = life.Animals.Select(animal => animal with { Watering = null }).ToArray()
                };
                State = State with { Life = docked };
                if (delta != null) delta = delta with { Life = docked };
            }
        }
        State = State with { Voyage = voyage, Departed = departing };
        return delta == null ? null : delta with { Departed = departing, Voyage = voyage != before.Voyage ? voyage : null };
    }

    private RailwayGame? _nextStation;
    private WalkerPursuit _pursuit = new();

    public void PrepareArrival(RailwayGame station)
    {
        if (station.State.Seed == Voyage.RouteSeed(State.Seed, 4) && station.State.Layout == State.Layout &&
            State.Players.Select(p => p.Id).SequenceEqual(station.State.Players.Select(p => p.Id))) _nextStation = station;
    }

    private void Arrive(Voyage voyage)
    {
        var next = _nextStation ?? new RailwayGame(State.Players.Select(p => p.Id), Voyage.RouteSeed(State.Seed, 4), State.Layout);
        Map = next.Map;
        _nextStation = null;
        _pursuit = new();
        State = next.State with
        {
            Tick = voyage.Arrival,
            Voyage = voyage,
            Life = CompanionJourney.Arrive(Map, State.Life!, next.State.Life!)
        };
        _orders.Clear();
        _dogNames.Clear();
    }
}
