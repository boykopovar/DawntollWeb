using Dawntoll.Core.Simulation.Game;
using Dawntoll.Tests;
using Dawntoll.Core.Multiplayer;
using Dawntoll.Core.Networking;
using Dawntoll.Core.Simulation;
using Dawntoll.Core.Simulation.Voyages;
using Dawntoll.Core.World;
using Dawntoll.Core.World.Actors;
using Dawntoll.Core.World.Landscape;
using System.Text.Json;

using static Dawntoll.Tests.CheckSuite;

namespace Dawntoll.Tests.Checks.Gameplay;

internal static class VoyagesChecks
{
    public static void Register()
    {
        Check("local simulation matches a broadcasting host and can resume sending deltas", () =>
        {
            var seed = new RailwayGame([1, 2], 42).State;
            var local = new RailwayGame(seed);
            var networked = new RailwayGame(seed);
            var order = new PlayerOrder(60, 0, 90, false, false);
            local.Input(1, order);
            networked.Input(1, order);

            for (var tick = 0; tick < 35; tick++)
            {
                local.AdvanceLocal();
                networked.Step();
            }

            Assert(JsonSerializer.Serialize(local.State) == JsonSerializer.Serialize(networked.State));
            Assert(JsonSerializer.Serialize(local.Step()) == JsonSerializer.Serialize(networked.Step()));
        });

        Check("a lone crew member collects parts and starts the timed hold", () =>
        {
            var game = new RailwayGame([1], 42);
            game = new(game.State with { Walkers = game.State.Walkers.Select(w => w with { Health = 0 }).ToArray() });
            void Walk(GroundPoint point)
            {
                for (var i = 0; i < 180; i++)
                {
                    var position = game.State.Players[0].Position;
                    if (point.DistanceSquared(position) < 4000) return;
                    var degrees = (int)Math.Round(Math.Atan2(point.X - position.X, point.Z - position.Z) * 180 / Math.PI);
                    game.Input(1, new(100, 0, (degrees + 360) % 360, false, true));
                    game.Step();
                }
                throw new Exception("Destination unreachable");
            }
            foreach (var supply in game.State.Supplies.Take(RailwayGame.RepairCost))
            {
                Walk(supply.Position);
                game.Input(1, new(0, 0, 0, true, true));
                game.Step();
                Walk(RailwayGame.Train);
                game.Input(1, new(0, 0, 0, false, true));
                game.Step();
            }
            Assert(game.State.Repaired == RailwayGame.RepairCost && !game.State.Departed);
            Assert(game.State.Voyage.Phase == VoyagePhase.Hold && game.State.Voyage.HoldTicks == 600);
        });

        Check("the daytime panorama has its own duration and continuous shot boundaries", () =>
        {
            for (var shot = 0; shot <= Voyage.ArrivalShot; shot++)
            {
                var start = Voyage.ShotStart(shot);
                var duration = Voyage.ShotDuration(shot);
                Assert(Voyage.TravelShot(start) == shot);
                Assert(Voyage.TravelShot(start + duration - .001f) == shot);
                if (shot < Voyage.ArrivalShot) Assert(start + duration == Voyage.ShotStart(shot + 1));
                else Assert(start + duration == Voyage.TravelTicks);
            }
            Assert(Voyage.ShotDuration(Voyage.DayShot) == 160);
        });

        Check("a voyage enforces dawn, crew survival and a synchronized overnight arrival", () =>
        {
            var initial = new RailwayGame([1, 2], 42).State;
            var earlierLayout = initial;
            var late = new RailwayGame(earlierLayout with { Tick = earlierLayout.Voyage.SunriseAt(earlierLayout.Layout) - 1 });
            late.Step();
            Assert(late.State.Voyage.Loss == Loss.Dawn);
            var ended = late.State.Tick;
            late.Step();
            Assert(late.State.Tick == ended);
            var at = initial.Players[0].Position;
            var fatal = initial with
            {
                Tick = 100,
                Players = [initial.Players[0] with { Health = 1 }, initial.Players[1]],
                Walkers = [new(0, at, 2, Attack: new(1, 101))]
            };
            var alone = new RailwayGame(fatal with { Players = [fatal.Players[0]] });
            alone.Step();
            Assert(alone.State.Voyage.Loss == Loss.Crew);
            var hold = new RailwayGame(fatal with { Repaired = 4, Voyage = new(0, 0, VoyagePhase.Hold, 99) });
            hold.Step();
            Assert(hold.State.Voyage is { Loss: Loss.Casualty, Casualty: 1 });
            var frame = initial with
            {
                Repaired = 4,
                Tick = 2399,
                Walkers = initial.Walkers.Select(w => w with { Health = 0 }).ToArray()
            };
            var host = new RailwayGame(frame);
            var guest = new RailwayGame(host.State);
            Assert(guest.Apply(host.Step()));
            Assert(host.State.Walkers.All(w => w.Health > 0) && guest.State.Walkers.SequenceEqual(host.State.Walkers));
            var safe = host.State with { Tick = host.State.Voyage.Since + 599 };
            host = new RailwayGame(safe);
            guest = new RailwayGame(host.State);
            Assert(guest.Apply(host.Step()) && host.State.Voyage.Phase == VoyagePhase.Boarding);
            for (var i = 0; i < Voyage.BoardingTicks * 2 + Voyage.TravelTicks; i++) Assert(guest.Apply(host.Step()));
            Assert(host.State.Voyage.Phase == VoyagePhase.Victory && guest.State.Voyage == host.State.Voyage);
            guest = new RailwayGame(guest.State);
            for (var i = 1; i < Voyage.VictoryTicks; i++) Assert(guest.Apply(host.Step()));
            Assert(host.State.Seed == frame.Seed && !host.State.Voyage.Interactive);
            Assert(guest.Apply(host.Step()));
            Assert(host.State.Voyage is { Level: 2, Phase: VoyagePhase.Repair, HoldTicks: 1200 } && host.State.Seed != frame.Seed);
            Assert(host.State.Voyage.Arrival == host.State.Tick && host.State.Repaired == 0);
            Assert(guest.State.Seed == host.State.Seed && guest.State.Voyage == host.State.Voyage &&
                guest.State.Supplies.SequenceEqual(host.State.Supplies));
        });

        Check("seven levels scale repair deadlines and preserve travelling companions", VoyageProgressionChecks.Run);

        Check("roof ladder, cannon, and awning replicate", RoofDefenseChecks.Run);
        Check("building salvage, staging, fastening, and reinforcement persist", BuildingDefenseChecks.Run);
    }
}
