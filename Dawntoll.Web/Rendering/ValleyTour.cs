using Dawntoll.Core.Simulation.Game;
using Dawntoll.Core.Simulation;
using Dawntoll.Web.Rendering.Graphics;
using Dawntoll.Web.Rendering.Scene;
using System.Numerics;
using Microsoft.JSInterop;

namespace Dawntoll.Web.Rendering;

public sealed class ValleyTour
{
    private readonly RailwayGame _game;
    private readonly ValleyRenderer _renderer;
    private readonly float _setback;
    private readonly float _altitude;
    private readonly Vector2 _sunward;
    private double _last;
    private double _elapsed;
    private double _pending;

    public ValleyTour(int seed)
    {
        _game = new([], seed);
        var sun = _game.Map.Sky.Sun(.8f);
        _sunward = Vector2.Normalize(new(sun.X, sun.Z));
        _renderer = new(0, 0, _game.Map);
        var setback = 16f;
        var altitude = FlightAltitude(setback);
        while (altitude > 20 && setback > 8)
        {
            setback -= 2;
            altitude = FlightAltitude(setback);
        }
        _setback = setback;
        _altitude = altitude;
    }

    private Vector2 FlightPath(float phase, float setback) =>
        new Vector2(_sunward.Y, -_sunward.X) * (setback - 2.8f * MathF.Sin(phase)) -
        _sunward * (24 + 6 * MathF.Cos(phase));

    private float Skyline(Vector2 p)
    {
        var point = new GroundPoint((int)MathF.Round(p.X * 100), (int)MathF.Round(p.Y * 100));
        var ground = (float)_game.Map.GroundHeight(point) * .01f;
        foreach (var site in _game.Map.Shelters)
            if (!site.IsRailcar && site.Bounds.Contains(point, 80))
                return (site.FloorHeight + site.WallHeight) * .01f + 1.6f;
        foreach (var tree in _game.Map.Forest.Trees)
            if (point.DistanceSquared(tree.Position) < 150 * 150) ground = Math.Max(ground, (float)_game.Map.GroundHeight(tree.Position) * .01f + tree.Height * .01f);
        return ground;
    }

    private float FlightAltitude(float setback)
    {
        var altitude = 9f;
        var sun = ValleyLight.At(_game.Map.Sky, .70f).Sun;
        for (var i = 0; i < 16; i++)
        {
            var eye = FlightPath(MathF.Tau * i / 16, setback);
            for (var j = 0; j < 18; j++)
            {
                var t = j / 20f;
                var ground = Skyline(Vector2.Lerp(eye, Vector2.Zero, t));
                altitude = Math.Max(altitude, (ground + 1.2f - 2 * t) / (1 - t));
            }
            for (var d = 0; d < 96; d += 2)
            {
                var ground = Skyline(eye + new Vector2(sun.X, sun.Z) * d);
                altitude = Math.Max(altitude, ground + 2 - sun.Y * d);
            }
        }
        return altitude;
    }

    public void Render(IJSInProcessObjectReference gpu, double now)
    {
        var dt = _last == 0 ? 0 : Math.Clamp((now - _last) / 1000, 0, .2);
        _last = now;
        _elapsed += dt;
        _pending += dt;
        while (_pending >= .1)
        {
            _game.AdvanceLocal();
            _pending -= .1;
        }
        var phase = (float)_elapsed * .048f;
        var path = FlightPath(phase, _setback);
        var eye = new Vector3(path.X, _altitude + 1 - MathF.Cos(phase), path.Y);
        var train = Vector3.Normalize(new Vector3(0, 1.5f, -4) - eye);
        var dawn = Math.Min(1, (float)_game.State.Tick / RailwayGame.SunriseTick);
        var sun = ValleyLight.At(_game.Map.Sky, dawn).Sun;
        var look = Vector3.Normalize(Vector3.Lerp(train, Vector3.Normalize(new Vector3(sun.X, Math.Max(.14f, sun.Y), sun.Z)), .48f));
        _renderer.Flyover(gpu, _game.State, now, eye, eye + look);
    }
}
