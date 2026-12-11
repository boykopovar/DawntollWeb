using Dawntoll.Web.Rendering.Graphics;
using Dawntoll.Core.Simulation;
using Dawntoll.Core.World.Actors;
using System.Numerics;

namespace Dawntoll.Web.Rendering.Scene;

public sealed partial class ValleyRenderer
{
    private readonly Dictionary<int, Stride> _animalGaits = [];
    private DeerAppearance[]? _deer;

    private void WildlifePose(RenderInterval interval, bool refreshFar, float nearDelta)
    {
        if (interval.End.Life is not { } life) return;
        _deer ??= DeerAppearance.Herd(interval.End.Seed, life.Animals);
        foreach (var animal in life.Animals)
        {
            if (animal.Harvested) continue;
            var old = interval.Start.Life?.Animals[animal.Id] ?? animal;
            var destination = Position(animal.Position);
            var following = animal.Owner != 0 && animal.Health > 0 && interval.End.Voyage.Cinematic;
            var far = !following && Vector3.DistanceSquared(destination, _farEye) > 30 * 30;
            if (far && !refreshFar) continue;
            var root = following ? _film.Companion(interval.End, animal, interval.Tick, FilmShot) : Vector3.Lerp(Position(old.Position), destination, interval.Blend);
            var dt = far ? _farDelta : nearDelta;
            var output = far ? _distantFigures : _instances;
            var yaw = (old.Heading + MathF.IEEERemainder(animal.Heading - old.Heading, 360) * interval.Blend) * MathF.PI / 180;
            if (following)
            {
                var forward = _film.Companion(interval.End, animal, interval.Tick + .5f, FilmShot) - root;
                yaw = forward.LengthSquared() > .0001f ? MathF.Atan2(forward.X, forward.Z) : 0;
            }
            var hare = animal.Kind == AnimalKind.Hare;
            var bear = animal.Kind == AnimalKind.Bear;
            var deer = animal.Kind == AnimalKind.Deer;
            var wolf = animal.Kind == AnimalKind.Wolf;
            var (h, w, l, coat) = animal.Kind switch
            {
                AnimalKind.Bear => (.91f, .34f, .66f, new Vector3(.35f, .235f, .16f)),
                AnimalKind.Deer => (1.03f, .225f, .69f, new Vector3(.54f, .30f, .145f)),
                AnimalKind.Wolf => (.67f, .17f, .46f, new Vector3(.43f, .43f, .39f)),
                _ => (.25f, .12f, .22f, new Vector3(.49f, .41f, .32f))
            };
            var appearance = _deer[animal.Id];
            coat *= deer ? appearance.Coat : .88f + (animal.Id * 13 % 19) * .013f;
            var pale = Vector3.Lerp(coat, new(.87f, .82f, .7f), bear ? .25f : .57f);
            var dark = coat * .48f;
            var alive = animal.Health > 0;
            if (!_animalGaits.TryGetValue(animal.Id, out var gait))
                _animalGaits[animal.Id] = gait = new(root, animal.Id * .13f);
            var distance = Vector2.Distance(new(root.X, root.Z), new(gait.Previous.X, gait.Previous.Z));
            gait.Previous = root;
            gait.Phase = (gait.Phase + (alive ? Math.Min(distance, 1) / (hare ? .85f : bear ? 2.6f : 1.95f) : 0)) % 1;
            var speed = following ? distance / Math.Max(.001f, dt) * 10 : animal.Speed;
            gait.Weight = float.Lerp(gait.Weight, alive && speed > 0 ? Math.Min(1, speed / 32f) : 0, 1 - MathF.Exp(-dt * 10));
            var cycle = gait.Phase * MathF.Tau;
            var weight = gait.Weight;
            var sipping = alive && !following && animal.Watering is { DrinkingSince: > 0 };
            gait.Watering = float.Lerp(gait.Watering, sipping ? 1 : 0, 1 - MathF.Exp(-dt * 4));
            var drink = gait.Watering;
            var breath = alive ? MathF.Sin(interval.Tick * .23f + animal.Id) : 0;
            var bob = alive ? (hare ? .16f : .035f) * weight * MathF.Abs(MathF.Sin(cycle)) + breath * .008f : 0;
            var hit = HitStrength(interval.Tick, animal.LastHitTick);
            void Form(Vector3 center, Vector3 size, Vector3 color, float pitch = 0, float roll = 0, float taper = 1)
            {
                if (!alive) { center = new(center.Y - h, -center.X + w, center.Z); roll -= MathF.PI / 2; }
                Box(root + Rotate(center, yaw), size, color, yaw, taper, pitch: pitch, roll: roll,
                    coating: hit > 0 ? .5f + hit * .48f : 0, output: output);
            }
            void Bone(Vector3 a, Vector3 b, float width, float depth, Vector3 color, float taper = 1)
            {
                var axis = b - a;
                var length = axis.Length();
                Form((a + b) * .5f, new(width, length * .58f, depth), color, MathF.Atan2(axis.Z, axis.Y),
                    -MathF.Asin(Math.Clamp(axis.X / length, -1, 1)), taper);
            }
            var back = new Vector3(0, h + bob, -l * .54f);
            var chest = new Vector3(0, h + bob + (bear ? .09f : .02f), l * .40f);
            chest.Y -= drink * .12f;
            var depth = bear ? .36f : deer ? .30f : hare ? .15f : .215f;
            Form(back, new(w * .97f, depth * .94f, l * .64f), coat * .95f);
            Form(chest, new(w, depth, l * .76f), coat);
            var idle = (1 - weight) * (.5f + .5f * MathF.Sin(interval.Tick * .095f + animal.Id));
            var dip = alive ? idle * .12f : 0;
            var skull = chest + new Vector3(0, (bear || hare ? .13f : .19f) - dip, l * .94f + dip * .35f);
            skull += new Vector3(0, -(h + .16f) * drink, .20f * drink);
            skull.Y += MathF.Sin(interval.Tick * 1.7f + animal.Id) * .014f * drink;
            if (deer)
                StagHead();
            else
            {
                var skullWidth = bear ? .174f : hare ? .081f : .114f;
                Bone(chest, skull, w * (wolf ? .91f : .77f), w * .93f, coat);
                Form(skull, new(skullWidth, skullWidth * 1.04f, skullWidth * 1.38f), coat);
                var muzzle = skull + new Vector3(0, -skullWidth * .36f, skullWidth * 1.37f);
                Form(muzzle, new(skullWidth * .68f, skullWidth * .57f, skullWidth * .94f), pale);
                if (!far) Form(muzzle + Vector3.UnitZ * (skullWidth * .81f), new(skullWidth * .47f, skullWidth * .31f, skullWidth * .24f), dark * .52f);
                for (var side = -1; side <= 1; side += 2)
                {
                    var ear = skull + new Vector3(side * skullWidth * .73f, skullWidth * (hare ? 2.1f : 1.14f), -skullWidth * .48f);
                    Form(ear, new(skullWidth * .45f, hare ? .145f : bear ? .066f : .098f, skullWidth * .37f),
                        dark, -.25f + breath * .06f, -side * .20f, wolf || hare ? .47f : .88f);
                    if (far) continue;
                    Form(skull + new Vector3(side * skullWidth * .88f, skullWidth * .21f, skullWidth * .63f),
                        new(.014f, .018f, .021f), dark * .25f);
                    if (wolf) Form(chest + new Vector3(side * w * .54f, -.044f, .19f), new(.094f, .12f, .09f), pale, .38f);
                }
            }
            for (var side = -1; side <= 1; side += 2)
            {
                for (var end = -1; end <= 1; end += 2)
                {
                    var phase = cycle + (hare ? (end > 0 ? 2.1f : 0) + side * .18f : side * end > 0 ? MathF.PI : 0);
                    var swing = weight * MathF.Sin(phase);
                    var lift = weight * Math.Max(0, MathF.Cos(phase));
                    var hip = new Vector3(side * w * .71f, h + bob - .04f, end * l * .64f);
                    var foot = new Vector3(hip.X, .048f + h * .16f * lift, hip.Z + h * (hare ? .64f : .39f) * swing);
                    var knee = Vector3.Lerp(hip, foot, .46f) + Vector3.UnitZ * (end < 0 ? .17f : -.06f) * h;
                    var hock = Vector3.Lerp(knee, foot, .58f) - Vector3.UnitZ * (end < 0 ? .20f : .025f) * h;
                    var thick = w * (bear ? .52f : hare && end < 0 ? .68f : .36f);
                    Bone(hip, knee, thick, thick * 1.25f, coat);
                    if (far) Bone(knee, foot, thick * .63f, thick * .68f, dark);
                    else
                    {
                        Bone(knee, hock, thick * .71f, thick * .77f, coat * .87f);
                        Bone(hock, foot, thick * .49f, thick * .51f, dark);
                        Form(foot + Vector3.UnitZ * .025f, new(thick * .81f, .038f, hare && end < 0 ? .103f : thick * 1.2f), deer ? dark * .53f : dark);
                    }
                }
            }
            var tail = back - new Vector3(0, -.04f, l * .46f);
            var tip = tail + new Vector3(wolf ? breath * .075f : 0, wolf ? -.26f : -.04f, wolf ? -.39f : -.1f);
            Bone(tail, tip, wolf ? .086f : .065f, wolf ? .095f : .075f, hare || deer ? pale : dark);
            if (animal.Owner != 0) Form(Vector3.Lerp(chest, skull, .72f), new(w * .8f, w * .69f, .038f), new(.16f, .45f, .40f), -.35f);

            void StagHead()
            {
                var nod = alive ? .10f + idle * .65f * (1 - drink) + .55f * drink : .15f;
                var poll = chest + new Vector3(0, .52f - nod * .35f, .48f + nod * .24f);
                poll += new Vector3(0, -1.30f * drink, .30f * drink);
                var sine = MathF.Sin(nod);
                var cosine = MathF.Cos(nod);
                Vector3 Head(float x, float y, float z) => poll + new Vector3(x, y * cosine - z * sine, y * sine + z * cosine);
                var mane = coat * .69f;
                Bone(chest + new Vector3(0, -.045f, .03f), poll, .234f, .245f, mane, .52f);
                Form(back - new Vector3(0, -.015f, .28f), new(.194f, .221f, .175f), pale);
                Form(poll, new(.124f, .138f, .168f), mane, nod);
                var nose = Head(0, -.094f, .281f);
                Bone(Head(0, -.024f, .043f), nose, .106f, .095f, coat, .65f);
                Form(nose, new(.067f, .054f, .062f), dark * .34f, nod);
                var horn = new Vector3(.46f, .32f, .205f);
                var ivory = new Vector3(.83f, .72f, .52f);
                for (var side = -1; side <= 1; side += 2)
                {
                    var ear = Head(side * .196f, .096f, -.079f);
                    Form(ear, new(.054f, .148f, .049f), coat, nod - .28f, -side * .99f, .42f);
                    if (!far)
                    {
                        Form(ear + new Vector3(0, 0, .026f), new(.034f, .101f, .027f), pale, nod - .28f, -side * .99f, .37f);
                        Form(Head(side * .109f, .018f, .083f), new(.022f, .021f, .029f), dark * .2f);
                    }
                    if (appearance.Tines == 0) continue;
                    var height = appearance.RackHeight + side * .031f;
                    Vector3 Rack(float x, float y, float z) =>
                        Head(side * (.071f + x * appearance.RackWidth), .093f + y * height, z * height);
                    var burr = Rack(0, 0, -.038f);
                    var brow = Rack(.085f, .14f, -.061f);
                    var beam = Rack(.26f, .31f, -.19f);
                    var crown = Rack(.41f, .51f, -.35f);
                    Bone(burr, brow, .051f, .048f, horn);
                    Bone(brow, beam, .045f, .043f, horn, .86f);
                    Bone(beam, crown, .037f, .034f, horn, .74f);
                    Bone(brow, Rack(.15f, .34f, .13f), .034f, .031f, ivory, .13f);
                    if (appearance.Tines >= 3)
                        Bone(beam, Rack(.315f, .56f, -.035f), .030f, .027f, ivory, .12f);
                    Bone(crown, Rack(.37f, .77f, -.28f), .028f, .026f, ivory, .10f);
                    if (appearance.Tines >= 4)
                        Bone(crown, Rack(.46f, .69f, -.51f), .028f, .025f, ivory, .12f);
                }
            }
        }
    }

    private void DroneHull(ValleyLife life, ValleyLife previous)
    {
        var drone = life.Drone;
        if (drone.Pilot != 0 && drone.Pilot == localId) return;
        var oldDrone = previous.Drone.Pilot == drone.Pilot ? previous.Drone : drone;
        var origin = DronePosition(oldDrone);
        var flight = DronePosition(drone) - origin;
        var heading = drone.Heading * MathF.PI / 180;
        void Part(Vector3 offset, Vector3 size, Vector3 color, float angle = 0) =>
            Box(origin + Rotate(offset, heading), size, color, heading + angle, travel: flight);

        Part(new(0, 0, 0), new(.16f, .065f, .22f), Iron);
        Part(new(0, .068f, -.06f), new(.123f, .014f, .097f), new(.95f, .62f, .22f));
        Part(new(0, .027f, .20f), new(.082f, .060f, .048f), new(.10f, .13f, .14f));
        Part(new(0, .027f, .25f), new(.038f, .034f, .017f), new(.20f, .59f, .70f));
        Part(new(0, 0, 0), new(.045f, .022f, .39f), Iron, MathF.PI / 4);
        Part(new(0, 0, 0), new(.045f, .022f, .39f), Iron, -MathF.PI / 4);
        foreach (var x in new[] { -.26f, .26f })
            foreach (var z in new[] { -.26f, .26f })
            {
                Part(new(x, .033f, z), new(.050f, .054f, .050f), Iron);
                Part(new(x, -.011f, z), new(.043f, .018f, .043f), z > 0 ? new(.95f, .42f, .16f) : new(.15f, .77f, .66f));
            }
    }

    private float _rotorAngle;
    private float _rotorSpeed;

    private void Rotors(RenderInterval interval, float dt)
    {
        if (interval.End.Life?.Drone is not { } drone) return;
        _rotorSpeed = float.Lerp(_rotorSpeed, drone.Pilot == 0 ? 0 : 42, 1 - MathF.Exp(-dt * 7));
        _rotorAngle = (_rotorAngle + _rotorSpeed * dt) % MathF.Tau;
        if (drone.Pilot != 0 && drone.Pilot == localId) return;
        var old = interval.Start.Life?.Drone;
        var at = DronePosition(drone);
        if (old?.Pilot == drone.Pilot) at = Vector3.Lerp(DronePosition(old), at, interval.Blend);
        var yaw = drone.Heading * MathF.PI / 180;
        for (var x = -1; x <= 1; x += 2)
            for (var z = -1; z <= 1; z += 2)
                Box(at + Rotate(new(x * .26f, .093f, z * .26f), yaw), new(.164f, .012f, .026f),
                    new(.53f, .56f, .55f), yaw + x * z * _rotorAngle + x * .57f);
    }

    private Vector3 DronePosition(SurveyDrone drone) => drone.Pilot == 0
        ? Position(drone.Pad) + Vector3.UnitY * .08f
        : new(drone.Position.X * .01f, drone.Elevation * .01f, drone.Position.Z * .01f);
}
