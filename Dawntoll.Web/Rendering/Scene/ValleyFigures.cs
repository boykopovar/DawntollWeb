using Dawntoll.Core.Simulation.Game;
using Dawntoll.Core.Simulation.Voyages;
using Dawntoll.Core.Simulation.Defense;
using Dawntoll.Web.Rendering.Scene.Animation;
using Dawntoll.Core.Simulation;
using Dawntoll.Core.World;
using Dawntoll.Core.World.Actors;
using Dawntoll.Web.Rendering.Graphics;
using System.Numerics;
using Microsoft.JSInterop;

namespace Dawntoll.Web.Rendering.Scene;

public sealed partial class ValleyRenderer
{
    private sealed class Stride(Vector3 root, float phase)
    {
        public Vector3 Previous = root;
        public float Phase = phase;
        public float Weight;
        public Vector3 Direction = Vector3.UnitZ;
        public float Windup;
        public float Strike;
        public float Watering;
    }

    private readonly Dictionary<int, Stride> _strides = [];
    private readonly Dictionary<int, (FallenBody Body, bool BarbedWire, Instance[] Mesh)> _sleeping = [];
    private double _poseTime;
    private double _farTime;
    private float _farDelta;
    private Vector3 _farEye;
    private WorldFrame? _farFrame;
    private int _costumeSeed;
    private static readonly Vector3[] Jackets = [new(.29f, .34f, .23f), new(.39f, .24f, .20f), new(.24f, .31f, .37f), new(.49f, .42f, .26f), new(.25f, .28f, .29f)];

    private readonly List<Instance> _distantFigures = [];
    private byte[] _nearPose = [], _farPose = [], _localPose = [];

    private void Animate(IJSInProcessObjectReference gpu, RenderInterval interval, double now, Vector3 eye)
    {
        var dt = (float)Math.Clamp((now - _poseTime) * .001, 0, .12);
        _poseTime = now;
        _costumeSeed = interval.End.Seed;
        _instances.Clear();
        var refreshFar = now - _farTime >= 50 || !ReferenceEquals(interval.End, _farFrame) || Vector3.DistanceSquared(eye, _farEye) > 4;
        if (refreshFar)
        {
            _farDelta = (float)Math.Clamp((now - _farTime) * .001, 0, .12);
            _farTime = now;
            _farEye = eye;
            _farFrame = interval.End;
            _distantFigures.Clear();
        }
        bool Distant(Vector3 point) => Vector3.DistanceSquared(_farEye, point) > 24 * 24;
        _film.AdvanceBoarding(interval.End, interval.Tick);
        foreach (var body in interval.End.Bodies ?? [])
        {
            if (body.Actor < 0 && body.Born > interval.Tick) continue;
            var far = Distant(body.Point(Joint.Chest));
            if (far && !refreshFar) continue;
            var target = far ? _distantFigures : _instances;
            var barbedWire = body.Actor < 0 && (body.Wire ?? (Array.Find(interval.End.Walkers, w => w.Id == ~body.Actor)?.BarbedWire == true));
            if (body.Velocity == null && _sleeping.TryGetValue(body.Id, out var saved) &&
                ReferenceEquals(saved.Body, body) && saved.BarbedWire == barbedWire)
            {
                target.AddRange(saved.Mesh);
                continue;
            }
            var old = interval.Start.Bodies is { } prior && body.Id < prior.Length ? prior[body.Id] : body;
            var begin = target.Count;
            Figure(body.Actor, Vector3.Zero, Vector3.Zero, 0, 0, 1, 0, false, rig: new(old, body, interval.Blend), hit: body.Actor < 0 ? HitStrength(interval.Tick, body.Born) : 0, output: target, barbedWire: barbedWire);
            if (body.Velocity == null && interval.Tick - body.Born >= 4 && (ReferenceEquals(old, body) || interval.Blend >= 1))
                _sleeping[body.Id] = (body, barbedWire, target.GetRange(begin, target.Count - begin).ToArray());
        }
        foreach (var w in interval.End.Walkers)
        {
            var prior = interval.Start.Walkers;
            var old = (uint)w.Id < (uint)prior.Length && prior[w.Id].Id == w.Id ? prior[w.Id] : Array.Find(prior, x => x.Id == w.Id) ?? w;
            if (w.Health > 0 && (old.Health == 0 || old.Position.DistanceSquared(w.Position) > 300 * 300)) old = w;
            if ((interval.Tick < interval.End.Tick ? old.Health : w.Health) == 0) continue;
            var at = WalkerPosition(w);
            var far = Distant(at);
            if (far && !refreshFar) continue;
            var target = far ? _distantFigures : _instances;
            if (_film.Fall(w.Id, interval.Tick) is { } fall)
            {
                Figure(~w.Id, Vector3.Zero, Vector3.Zero, 0, 0, 1, 0, false, rig: fall,
                    output: target, barbedWire: w.BarbedWire);
                continue;
            }
            var impact = interval.Tick >= w.HitTick ? w : old;
            Figure(~w.Id, WalkerPosition(old), at, old.Heading, w.Heading, interval.Blend, far ? _farDelta : dt, false,
                hit: HitStrength(interval.Tick, impact.HitTick), push: new(impact.PushX, 0, impact.PushZ),
                output: target, barbedWire: w.BarbedWire,
                attack: AttackPose(interval, old, w), roof: w.Roof);
        }
        void Player(PlayerState p)
        {
            if (p.Health == 0) return;
            if (interval.End.Voyage.Cinematic)
            {
                if (interval.End.Voyage.Phase != VoyagePhase.Boarding) return;
                var index = Array.IndexOf(interval.End.Players, p);
                var at = _film.Actor(interval.End, index, interval.Tick);
                var previous = _film.Actor(interval.End, index, interval.Tick - .1f);
                var bearing = at == previous ? p.Heading : (int)(MathF.Atan2(at.X - previous.X, at.Z - previous.Z) * 180 / MathF.PI);
                var elapsed = (interval.Tick - interval.End.Voyage.Since) / Voyage.BoardingTicks - index;
                var held = WorldInventory.Held(interval.End.Supplies, p.Id);
                Figure(p.Id, previous, at, bearing, bearing, 1, dt, elapsed is >= .77f and < 1, carrying: held != null,
                    sprinting: elapsed is >= 0 and < .77f, sweep: _film.Sweep(p.Id, interval.Tick), held: held);
                return;
            }
            var far = p.Id != localId && Distant(PlayerPosition(p));
            if (far && !refreshFar) return;
            var old = Array.Find(interval.Start.Players, x => x.Id == p.Id) ?? p;
            if (old.Health == 0) old = p;
            var tool = WorldInventory.Held(interval.End.Supplies, p.Id);
            var job = Work(interval, p.Id);
            var stroke = job == null ? 0 : WorkStroke(job, interval.Tick);
            var output = far ? _distantFigures : _instances;
            Figure(p.Id, PlayerPosition(old), PlayerPosition(p), old.Heading, p.Heading, interval.Blend, far ? _farDelta : dt,
                p.Lift > 0 && p.Roof == null, tool != null, output: output, roof: p.Roof, working: job != null, stroke: stroke);
            if (job == null || tool == null || p.Id == localId) return;
            var yaw = old.Heading * MathF.PI / 180 + MathF.IEEERemainder((p.Heading - old.Heading) * MathF.PI / 180, MathF.Tau) * interval.Blend;
            var hand = Vector3.Lerp(PlayerPosition(old), PlayerPosition(p), interval.Blend) +
                Rotate(WorkHand(stroke) * ActorAppearance.CrewHeight(p.Id), yaw);
            var first = _instances.Count;
            Item(tool.Kind, hand, yaw, .12f, 1, variant: tool.Id, pitch: -.42f + .99f * stroke, dirt: tool.Dirt);
            if (output == _distantFigures)
            {
                output.AddRange(_instances.GetRange(first, _instances.Count - first));
                _instances.RemoveRange(first, _instances.Count - first);
            }
        }
        foreach (var p in interval.End.Players) if (p.Id != localId) Player(p);
        WildlifePose(interval, refreshFar, dt);
        Rotors(interval, dt);
        var distance = Train.DepartureFilm.Distance(interval.End, interval.Tick, FilmShot);
        var voyage = interval.End.Voyage;
        var closure = Train.CarriageSteps.Closure(voyage, interval.Tick);
        foreach (var car in map.Shelters)
            if (car.IsRailcar) Train.CarriageSteps.Draw(_instances, car, distance, closure);
        Train.SteamEngine.Motion(_instances, distance, Train.DepartureFilm.WheelDistance(interval.End, interval.Tick));
        if (voyage.Phase == VoyagePhase.Hold)
            Train.SteamEngine.Exhaust(_instances, distance, (interval.Tick - voyage.Since) * .1f, idle: true);
        else if (voyage.Cinematic)
            Train.SteamEngine.Exhaust(_instances, distance, interval.Tick * .1f, idle: false);
        CopyPose(_instances, ref _nearPose);
        _instances.Clear();
        if (Array.Find(interval.End.Players, p => p.Id == localId) is { } self) Player(self);
        CopyPose(_instances, ref _localPose);
        if (refreshFar) CopyPose(_distantFigures, ref _farPose);
        gpu.InvokeVoid("poses", _nearPose, _localPose, refreshFar ? _farPose : null);
    }

    private static float HitStrength(float tick, int hit) =>
        hit > 0 ? Math.Clamp(1 - Math.Max(0, tick - hit) / 3.2f, 0, 1) : 0;
    private static Vector3 WorkHand(float stroke) => new(.30f, 1.42f - .38f * stroke, .31f + .23f * stroke);

    private static (float Windup, float Strike) AttackPose(RenderInterval interval, Walker old, Walker walker)
    {
        if ((walker.Attack ?? old.Attack) is not { } attack) return default;

        var duration = walker.BarbedWire ? RailwayGame.BarbedWindupTicks : RailwayGame.WalkerWindupTicks;
        var canceled = walker.Attack == null && (attack.ImpactTick > interval.End.Tick || walker.HitTick == attack.ImpactTick);
        var tick = canceled ? interval.Start.Tick : interval.Tick;
        var start = attack.ImpactTick - duration;
        const float extension = .85f;
        var charge = SurfaceNoise.Fade(Math.Clamp((tick - start) / (duration - extension), 0, 1));
        var strike = SurfaceNoise.Fade(Math.Clamp((tick - attack.ImpactTick + extension) / extension, 0, 1));
        var blend = canceled ? 1 - interval.Blend : 1;
        return (charge * (1 - strike) * blend, strike * blend);
    }
}
