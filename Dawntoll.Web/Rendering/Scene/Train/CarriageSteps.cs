using System.Numerics;
using Dawntoll.Core.Simulation.Voyages;
using Dawntoll.Core.World;
using Dawntoll.Web.Rendering.Graphics;
using Instance = Dawntoll.Web.Rendering.Scene.ValleyRenderer.Instance;

namespace Dawntoll.Web.Rendering.Scene.Train;

internal static class CarriageSteps
{
    public static float Closure(Voyage voyage, float tick)
    {
        if (voyage.Phase != VoyagePhase.Travel) return 0;
        var elapsed = tick - voyage.Since;
        var braking = elapsed - Voyage.ShotStart(Voyage.ArrivalShot);
        var t = braking < 0 ? Math.Clamp(elapsed / 16, 0, 1)
            : 1 - Math.Clamp(braking / Voyage.ShotDuration(Voyage.ArrivalShot), 0, 1);
        return t * t * (3 - 2 * t);
    }

    public static void Draw(List<Instance> parts, Shelter car, float distance, float closure)
    {
        const int count = 4;
        const float reach = .95f;
        var floor = car.FloorHeight * .01f;
        var pivot = new Vector3(car.Bounds.Right * .01f, floor, car.Center.Z * .01f + distance);
        var slope = MathF.Atan2(-floor, reach);
        var angle = float.Lerp(slope, MathF.PI / 2, closure);
        var axis = new Vector3(MathF.Cos(angle), MathF.Sin(angle), 0);
        var top = new Vector3(-axis.Y, axis.X, 0);
        var length = MathF.Sqrt(reach * reach + floor * floor);
        var treadAngle = closure * MathF.PI / 2;
        var treadNormal = new Vector3(-MathF.Sin(treadAngle), MathF.Cos(treadAngle), 0);
        var halfTread = float.Lerp(reach, length, closure) / (2 * count) - .002f;

        for (var i = 0; i < count; i++)
        {
            var at = pivot + axis * ((i + .5f) * length / count)
                + treadNormal * ((1 - closure) * floor / (2 * count) - .025f);
            parts.Add(new(at, Vector3.Zero, new(halfTread, .025f, .75f), new(.46f, .30f, .19f),
                new(0, 1, 0, treadAngle), new((float)Surface.Timber, 0)));
        }
        for (var side = -1; side <= 1; side += 2)
        {
            var at = pivot + axis * (.5f * length) - top * .047f + Vector3.UnitZ * (side * .62f);
            parts.Add(new(at, Vector3.Zero, new(.5f * length, .023f, .035f), new(.24f, .24f, .21f),
                new(0, 1, 0, angle), new((float)Surface.Metal, 0)));
        }
    }
}
