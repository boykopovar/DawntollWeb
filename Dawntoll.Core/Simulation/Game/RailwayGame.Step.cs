using Dawntoll.Core.Simulation.Defense;
using Dawntoll.Core.World;
using Dawntoll.Core.Simulation.Voyages;
using Dawntoll.Core.Simulation.Medicine;

using Dawntoll.Core.Simulation;

namespace Dawntoll.Core.Simulation.Game;

public sealed partial class RailwayGame
{
    private WorldDelta? StepField(bool replicate)
    {
        var previous = State;
        var players = previous.Players.ToArray();
        var walkers = previous.Walkers.ToArray();
        var supplies = previous.Supplies.ToArray();
        var animals = previous.Life!.Animals.ToArray();
        foreach (var (id, name) in _dogNames) animals[id] = animals[id] with { Name = name };
        _dogNames.Clear();
        var drone = previous.Life.Drone;
        var defense = previous.Defense;
        var cannons = previous.Cannons?.ToArray() ?? [];
        var repaired = previous.Repaired;
        var tick = previous.Tick + 1;
        var bodies = new List<FallenBody>(previous.Bodies ?? []);
        var steps = new List<FootSweep>();
        var damage = new FieldDamage(Map, previous, players, walkers, supplies, bodies, tick, _orders);

        WorldInventory.Advance(Map, supplies, tick);

        for (var i = 0; i < players.Length; i++)
        {
            var player = players[i];
            if (player.Health == 0)
            {
                if (tick - player.LastHitTick >= RespawnTicks)
                {
                    var cars = Map.Shelters.Where(s => s.Kind == ShelterKind.Coach).ToArray();
                    var random = new Random(unchecked(previous.Seed + tick * 65537 + player.Id));
                    var car = cars[random.Next(cars.Length)];
                    var spots = Enumerable.Range(-3, 7).Select(row => car.Center.Offset(25, row * 50)).OrderBy(_ => random.Next());
                    var spot = spots.MaxBy(p => Math.Min(6400, players.Where(other => other.Health > 0).Select(other => other.Position.DistanceSquared(p)).DefaultIfEmpty(6400).Min()));
                    players[i] = player with { Health = 3, Position = spot, LastHitTick = tick, Heading = 90, Lift = 0, VerticalSpeed = 0, Roof = null };
                }
                continue;
            }
            if (!_orders.TryGetValue(player.Id, out var order))
            {
                if (player.Lift == 0 && player.SwingItem == null && player.Roof == null) continue;
                var operatorId = player.Id;
                var cannon = Array.Find(cannons, c => c.OperatorId == operatorId);
                order = new(0, 0, player.Heading, false, false, Pitch: cannon?.Pitch ?? 0);
            }
            if (drone.Pilot == player.Id)
            {
                drone = order.Use ? ValleyLife.Dock(drone) : ValleyLife.Fly(Map, drone, order);
                _orders[player.Id] = order.Use
                    ? new(0, 0, player.Heading, false, false)
                    : order with { Attack = false, Drop = false, Jump = false };
                continue;
            }
            var beforeRoofStep = player;
            if (RoofDefense.StepPlayer(Map, ref player, order, supplies, cannons, tick, walkers, damage.HitWalker))
            {
                if (beforeRoofStep.Roof is { Travel: RoofTravel.Deck } && player.Roof == beforeRoofStep.Roof)
                    BodyDynamics.Feet(steps, Map, beforeRoofStep.Position, player.Position, player.Heading, tick, player.Id, player.Lift);
                players[i] = player;
                _orders[player.Id] = order with { Use = false, Drop = false, Attack = false, Jump = false };
                continue;
            }
            var angle = order.Heading * Math.PI / 180;
            var scale = (order.Sprint ? 78 : 45) / Math.Max(100, Math.Sqrt(order.Forward * order.Forward + order.Side * order.Side));
            var position = Map.Move(player.Position, (Math.Sin(angle) * order.Forward + Math.Cos(angle) * order.Side) * scale, (Math.Cos(angle) * order.Forward - Math.Sin(angle) * order.Side) * scale);
            BodyDynamics.Feet(steps, Map, player.Position, position, order.Heading, tick, player.Id, player.Lift);
            var verticalSpeed = order.Jump && player.Lift == 0 ? 46 : player.VerticalSpeed - 10;
            var lift = Math.Max(0, player.Lift + verticalSpeed);
            if (lift > 0 && Map.Shelters.FirstOrDefault(site => site.Bounds.Contains(position))?.Ceiling(position) is int ceiling && lift >= ceiling - 180)
            {
                lift = Math.Max(0, ceiling - 180);
                verticalSpeed = 0;
            }
            player = player with { Position = position, Heading = order.Heading, Lift = lift, VerticalSpeed = lift == 0 ? 0 : verticalSpeed };
            if (order.Use && !order.Drop && WorldInventory.Held(supplies, player.Id) == null)
            {
                var item = WorldInventory.Nearby(Map, player, supplies, repaired).Item;
                var (action, animal) = new ValleyLife(animals, drone).Nearby(Map, player, item?.Position);
                switch (action)
                {
                    case FieldAction.Launch:
                        drone = ValleyLife.Launch(Map, drone, player, order.Heading);
                        _orders[player.Id] = new(0, 0, player.Heading, false, false);
                        break;
                    case FieldAction.Collect:
                        animals[animal!.Id] = animal with { Harvested = true };
                        WorldInventory.CollectMeat(supplies, player, animal);
                        break;
                    default:
                        WorldInventory.Handle(Map, player, supplies);
                        break;
                }
            }
            else if (order.Use || order.Drop)
            {
                if (order.Drop || !WorldInventory.TryWrapBat(Map, player, supplies, walkers, bodies))
                    WorldInventory.Handle(Map, player, supplies, order.Drop);
            }
            else if (order.Attack && player.SwingItem == null && player.DressingReadyTick == 0 &&
                !WorldInventory.ApplyHeld(Map, player, supplies, ref repaired, tick, players, walkers, animals, ref defense, previous.Voyage.RequiredParts))
            {
                if (WorldInventory.Held(supplies, player.Id) is { Kind: ItemKind.Dressing } && player.Health < 3)
                    player = player with { DressingReadyTick = tick + DressingTicks };
                else if (WorldInventory.Held(supplies, player.Id) is { Kind: ItemKind.Meat } meat)
                {
                    var (action, animal) = new ValleyLife(animals, drone).Nearby(Map, player, null, meat);
                    if (action == FieldAction.Tame)
                        animals[animal!.Id] = animal with { Owner = player.Id, Health = ValleyLife.DogHealth, LastHitTick = 0 };
                    else if (action == FieldAction.Heal)
                        animals[animal!.Id] = animal with { Health = Math.Min(ValleyLife.DogHealth, animal.Health + 2), SafeTicks = 0 };
                    if (action is FieldAction.Tame or FieldAction.Heal) WorldInventory.SpendMeat(supplies, meat);
                }
                else if (WorldInventory.SwingReady(player, tick) &&
                    WorldInventory.Held(supplies, player.Id) is { } held && WorldInventory.IsMeleeWeapon(held.Kind))
                    player = player with { LastSwingTick = tick, SwingItem = held.Id };
            }
            if (player.SwingItem is int swingItem)
            {
                if (drone.Pilot == player.Id || WorldInventory.Held(supplies, player.Id) is not { } weapon || weapon.Id != swingItem)
                    player = player with { SwingItem = null };
                else if (tick - player.LastSwingTick >= SwingContactTicks)
                {
                    player = WorldInventory.Hit(Map, player, weapon, supplies, walkers, tick, out var killed, animals) with { SwingItem = null };
                    if (killed != null) damage.Fall(~killed.Id, killed.Position, killed.Lift, killed.Heading, player.Position);
                }
            }
            if ((order.Use || order.Drop || order.Attack || order.Jump) && drone.Pilot != player.Id)
                _orders[player.Id] = order with { Use = false, Drop = false, Attack = false, Jump = false };
            players[i] = player;
        }

        DefenseRules.Advance(Map, ref defense, supplies, players, walkers, animals, tick);

        AnimalBehavior.Advance(Map, animals, players, walkers, tick, damage.HitWalker, (player, source) => damage.HitPlayer(player, source, 1));

        var decoys = supplies.Where(s => s.NoiseTick > 0 && tick - s.NoiseTick < WorldInventory.ScrapNoiseTicks).ToArray();
        for (var i = 0; i < walkers.Length; i++)
        {
            var walker = walkers[i];
            if (walker.Health == 0) continue;
            if (RoofDefense.AdvanceWalker(Map, ref walker))
            {
                walkers[i] = walker;
                continue;
            }
            if (walker.PushX != 0 || walker.PushZ != 0)
            {
                walkers[i] = walker with
                {
                    Position = Map.Move(walker.Position, walker.PushX, walker.PushZ),
                    PushX = walker.PushX / 2,
                    PushZ = walker.PushZ / 2
                };
                continue;
            }
            var target = players.Where(p => p.Health > 0).MinBy(p => p.Position.DistanceSquared(walker.Position));
            var alarm = repaired >= previous.Voyage.RequiredParts;
            var decoy = walker.Roof == null ? decoys.Where(s => s.Position.DistanceSquared(walker.Position) <= WorldInventory.ScrapNoiseRadius * WorldInventory.ScrapNoiseRadius)
                .MinBy(s => s.Position.DistanceSquared(walker.Position)) : null;
            if (decoy == null && target is { Roof: null, Lift: < 95 } && walker.Roof == null && tick - target.LastHitTick >= HitProtectionTicks &&
                CrossesWalker(walker.Position, previous.Players[Array.IndexOf(players, target)].Position, target.Position))
            {
                damage.HitPlayer(target, walker.Position, walker.BarbedWire ? 2 : 1);
                walkers[i] = walker with { Heading = HeadingBetween(walker.Position, target.Position), Attack = null };
                continue;
            }
            if (DefenseRules.ResolveWalkerAttack(Map, ref defense, ref walker, tick))
            {
                walkers[i] = walker;
                continue;
            }
            if (walker.Attack is { } attack && (decoy != null || !alarm || attack.TargetId == target?.Id))
            {
                var victim = Array.Find(players, p => p.Id == attack.TargetId && p.Health > 0);
                if (victim is { Roof: null } && walker.Roof == null)
                {
                    var gap = Math.Sqrt(walker.Position.DistanceSquared(victim.Position));
                    var advance = Math.Clamp(gap - 55, 0, walker.BarbedWire ? 12 : 16) / Math.Max(1, gap);
                    walker = walker with
                    {
                        Heading = HeadingBetween(walker.Position, victim.Position),
                        Position = Map.Move(walker.Position,
                        (victim.Position.X - walker.Position.X) * advance, (victim.Position.Z - walker.Position.Z) * advance)
                    };
                }
                walkers[i] = walker with { Attack = tick < attack.ImpactTick ? attack : null };
                if (tick >= attack.ImpactTick && victim != null && WalkerCanReach(walker, victim))
                    damage.HitPlayer(victim, walker.Position, walker.BarbedWire ? 2 : 1);
                continue;
            }
            if (walker.Attack != null) walkers[i] = walker = walker with { Attack = null };
            var distance = target == null ? double.PositiveInfinity : Math.Sqrt(target.Position.DistanceSquared(walker.Position));
            var animal = alarm || decoy != null ? null : animals.Where(a => a.Health > 0 && (a.Owner != 0 || a.Kind == AnimalKind.Bear))
                .MinBy(a => a.Position.DistanceSquared(walker.Position));
            var animalDistance = animal == null ? double.PositiveInfinity : Math.Sqrt(animal.Position.DistanceSquared(walker.Position));
            var huntAnimal = walker.Roof == null && animal != null && animalDistance <= 810 && animalDistance <= distance;
            if (huntAnimal && WorldInventory.Reachable(Map, walker.Position, animal!.Position, 95))
            {
                var hitCooldown = animal.Owner != 0 ? 35 : 14;
                if (animal.LastHitTick == 0 || tick - animal.LastHitTick >= hitCooldown)
                    animals[animal.Id] = animal with { Health = Math.Max(0, animal.Health - (walker.BarbedWire ? 2 : 1)), LastHitTick = tick, SafeTicks = 0 };
                continue;
            }
            if (decoy == null && !huntAnimal && target != null && WalkerCanReach(walker, target))
            {
                if (tick - target.LastHitTick >= HitProtectionTicks)
                {
                    var windup = walker.BarbedWire ? BarbedWindupTicks : WalkerWindupTicks;
                    walkers[i] = walker with { Heading = HeadingBetween(walker.Position, target.Position), Attack = new(target.Id, tick + windup) };
                    continue;
                }
                if (distance <= 55) continue;
            }
            var beforeRoofPursuit = walker;
            if (decoy == null && RoofDefense.Pursue(Map, ref walker, target, walkers))
            {
                if (beforeRoofPursuit.Roof is { Travel: RoofTravel.Deck } && walker.Roof == beforeRoofPursuit.Roof)
                    BodyDynamics.Feet(steps, Map, beforeRoofPursuit.Position, walker.Position, walker.Heading, tick, ~walker.Id, walker.Lift);
                walkers[i] = walker;
                continue;
            }
            var destination = decoy?.Position ?? (huntAnimal ? animal!.Position : RoofDefense.PursuitPoint(Map, target, target?.Position ?? walker.Position));
            var speed = walker.BarbedWire ? 12 : 16;
            if (decoy == null && !alarm && !huntAnimal && distance > 2100)
            {
                var phase = (tick / 90 + walker.Id) * 1.91 + (previous.Seed % 97);
                destination = WalkerPopulation.Patrol(Map, supplies, walker.Id).Offset(240 * Math.Sin(phase), 240 * Math.Cos(phase));
                speed = walker.BarbedWire ? 4 : 5;
            }
            else if (!huntAnimal && target != null)
            {
                destination = DefenseRules.RouteWalker(Map, defense, walker, target with { Position = destination }, tick, out var barricadeAttack);
                if (barricadeAttack != null)
                {
                    walkers[i] = walker with { Attack = barricadeAttack, Heading = HeadingBetween(walker.Position, destination) };
                    continue;
                }
            }
            var dx = destination.X - walker.Position.X;
            var dz = destination.Z - walker.Position.Z;
            var stride = speed / Math.Max(speed, Math.Sqrt(dx * dx + dz * dz));
            var next = alarm || decoy != null ? _pursuit.Move(Map, walker, destination, speed, tick) : Map.Move(walker.Position, dx * stride, dz * stride);
            if (next != walker.Position)
            {
                walkers[i] = walker with { Position = next, Heading = HeadingBetween(walker.Position, next) };
                BodyDynamics.Feet(steps, Map, walker.Position, next, walkers[i].Heading, tick, ~walker.Id, 0);
            }
        }

        DressingTreatment.Advance(players, supplies, drone, tick);

        var changed = AdvanceBodies(previous, bodies, steps);
        if (drone.Pilot != 0 && players.Any(p => p.Id == drone.Pilot && p.Health == 0))
            drone = ValleyLife.Dock(drone);
        RoofDefense.ReleaseOperators(cannons, players, false);

        var life = new ValleyLife(animals, drone);
        State = new(tick, repaired, false, players, walkers, supplies, previous.Seed, bodies.ToArray(), previous.Layout, life, defense, cannons, previous.Voyage);
        if (!replicate) return null;

        var verify = tick % 30 == 0;
        return new(tick, repaired, State.Departed, verify ? players : players.Except(previous.Players).ToArray(),
            verify ? walkers : walkers.Except(previous.Walkers).ToArray(), supplies.Except(previous.Supplies).ToArray(),
            verify ? Checks(State) : null, changed.Count == 0 ? null : changed.ToArray(),
            verify || drone != previous.Life.Drone || !animals.SequenceEqual(previous.Life.Animals) ? life : null,
            verify || defense != previous.Defense ? defense : null,
            cannons.Length > 0 && (verify || !cannons.SequenceEqual(previous.Cannons!)) ? cannons : null);
    }

    private bool WalkerCanReach(Walker walker, PlayerState player) =>
        RoofDefense.CanReach(Map, walker, player, WalkerReach);

    private bool CrossesWalker(GroundPoint walker, GroundPoint from, GroundPoint to)
    {
        if (from == to || from.DistanceSquared(to) > 100 * 100 || from.DistanceSquared(walker) > WalkerReach * WalkerReach) return false;
        var dx = to.X - from.X;
        var dz = to.Z - from.Z;
        var fraction = Math.Clamp(((walker.X - from.X) * dx + (walker.Z - from.Z) * dz) / (double)from.DistanceSquared(to), 0, 1);
        return fraction > 0 && WorldInventory.Reachable(Map, walker, from.Offset(fraction * dx, fraction * dz), 42);
    }

    private static int HeadingBetween(GroundPoint from, GroundPoint to) =>
        ((int)Math.Round(Math.Atan2(to.X - from.X, to.Z - from.Z) * 180 / Math.PI) + 360) % 360;
}
