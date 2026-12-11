using System.Numerics;
using Dawntoll.Web.Rendering.Graphics;
using Instance = Dawntoll.Web.Rendering.Scene.ValleyRenderer.Instance;

namespace Dawntoll.Web.Rendering.Scene.Train;

internal static class SteamEngine
{
    private static readonly Vector3 Steel = new(.22f, .24f, .24f);
    private static readonly Vector3 Brass = new(.68f, .47f, .22f);
    private static readonly Vector3 Iron = new(.115f, .135f, .14f);

    private static Instance Part(Vector3 at, Vector3 size, Vector3 color, float pitch = 0, float roll = 0) =>
        new(at, Vector3.Zero, size, color, new(0, 1, pitch, roll), new((float)Surface.Metal, 0));

    public static IEnumerable<Instance> Hull()
    {
        yield return Part(new(0, .94f, 3.715f), new(.99f, .17f, 1.865f), Iron);
        for (var i = 0; i < 16; i++)
        {
            var angle = i * MathF.Tau / 16;
            var radial = new Vector3(-MathF.Sin(angle), MathF.Cos(angle), 0);
            var shell = new Vector3(0, 1.82f, 3.74f) + radial * .78f;
            yield return Part(shell, new(.159f, .045f, 1.64f), Steel, roll: angle);
            for (var band = 0; band < 3; band++)
                yield return Part(shell + radial * .045f + Vector3.UnitZ * (band - 1) * 1.12f, new(.169f, .028f, .046f), Brass, roll: angle);
            var door = new Vector3(0, 1.82f, 5.40f) + radial * .39f;
            yield return Part(door, new(.16f, .405f, .051f), Iron, roll: angle);
        }
        yield return Part(new(0, 2.95f, 4.91f), new(.22f, .43f, .23f), Iron);
        yield return Part(new(0, 3.40f, 4.91f), new(.32f, .11f, .32f), Steel);
        yield return Part(new(0, 2.70f, 3.02f), new(.29f, .22f, .28f), Brass);
        yield return Part(new(0, 2.53f, 5.44f), new(.18f, .15f, .09f), Brass);
        yield return Part(new(0, 2.53f, 5.54f), new(.13f, .10f, .025f), new(1, .78f, .39f));
        yield return Part(new(0, .92f, 5.70f), new(1.13f, .15f, .11f), new(.48f, .19f, .11f));
        for (var side = -1; side <= 1; side += 2)
        {
            yield return Part(new(side * .92f, 1.94f, 3.85f), new(.028f, .035f, 1.55f), Brass);
            yield return Part(new(side * .99f, .95f, 4.95f), new(.14f, .22f, .34f), Steel);
        }
        yield return Part(new(-.70f, .88f, -1.62f), new(.52f, .37f, .48f), new(.20f, .22f, .19f));
        var random = new Random(76);
        for (var lump = 0; lump < 26; lump++)
            yield return Part(new(-1.11f + random.NextSingle() * .82f, 1.27f + random.NextSingle() * .13f, -2 + random.NextSingle() * .76f),
                new(.12f, .10f, .13f), Iron * (.48f + random.NextSingle() * .34f), random.NextSingle(), random.NextSingle());
    }

    public static void Motion(List<Instance> parts, float distance, float wheelDistance)
    {
        const float radius = .57f;
        var rotation = wheelDistance / radius;
        for (var side = -1; side <= 1; side += 2)
        {
            var turn = rotation + (side > 0 ? MathF.PI / 2 : 0);
            var crank = new Vector3(0, .32f * MathF.Cos(turn), .32f * MathF.Sin(turn));
            for (var wheel = 0; wheel < 3; wheel++)
            {
                var hub = new Vector3(side * .74f, .85f, 1.65f + wheel * 1.25f + distance);
                for (var spoke = 0; spoke < 6; spoke++)
                {
                    var angle = spoke * MathF.PI / 6 + turn;
                    parts.Add(Part(hub, new(.085f, radius, .038f), Steel, angle));
                }
                for (var rim = 0; rim < 12; rim++)
                {
                    var angle = rim * MathF.Tau / 12 + turn;
                    parts.Add(Part(hub + new Vector3(0, radius * MathF.Cos(angle), radius * MathF.Sin(angle)),
                        new(.097f, .053f, .158f), Steel * 1.4f, angle));
                }
                parts.Add(Part(hub + crank + Vector3.UnitX * (side * .14f), new(.09f, .084f, .084f), Brass));
            }
            parts.Add(Part(new Vector3(side * .91f, .85f, 2.90f + distance) + crank, new(.055f, .065f, 1.29f), Brass));
            var tilt = MathF.Asin(crank.Y / 1.53f);
            parts.Add(Part(new Vector3(side * .99f, .85f + crank.Y * .5f, 4.15f + distance + crank.Z + .765f * MathF.Cos(tilt)),
                new(.053f, .058f, .765f), Steel * 1.7f, tilt));
        }
    }

    public static void Exhaust(List<Instance> parts, float distance, float steamTime, bool idle)
    {
        var count = idle ? 4 : 12;
        const float lifetime = 2.04f;
        for (var i = 0; i < count; i++)
        {
            var elapsed = steamTime - i * lifetime / count;
            if (elapsed < 0) continue;
            var age = elapsed % lifetime;
            var t = age / lifetime;
            var radiusPuff = (.16f + .53f * t) * Math.Min(1, (1 - t) * 5);
            if (idle) radiusPuff *= .45f;
            var at = new Vector3(MathF.Sin(i * 2.7f + age) * (idle ? .12f : .24f) * t,
                3.53f + (idle ? 1.4f : 2.6f) * t, 4.91f + distance - (idle ? .24f : 2.8f) * t * t);
            parts.Add(new(at, Vector3.Zero, new(radiusPuff, radiusPuff * .82f, radiusPuff), new Vector3(.69f, .70f, .66f) * (1 - .24f * t),
                new(i, .75f, t, i), Vector2.Zero));
        }
    }
}
