using Dawntoll.Core.Simulation.Defense;
using Dawntoll.Core.World;
using Dawntoll.Core.Simulation;
using Dawntoll.Web.Rendering.Graphics;
using Dawntoll.Web.Rendering.Scene.Lighting;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Dawntoll.Web.Rendering.Scene;

public sealed partial class ValleyRenderer
{
    internal const float RackTop = .835f;
    private byte[] Foundation()
    {
        _instances.Clear();
        Box(new(0, -.55f, 0), new(190, .5f, 190), new(.35f, .4f, .35f));
        return InstanceBytes();
    }

    private byte[] Scenery()
    {
        _instances.Clear();
        Rails();
        foreach (var lamp in _lanterns.Where(l => !l.OnTrain)) _instances.AddRange(lamp.Housing());
        _instances.AddRange(TrackPowerLine.Build(map, _lanterns));
        foreach (var site in map.Shelters.Where(s => !s.IsRailcar)) Structure(site);
        foreach (var roof in RoofDefense.Sites(map)) RoofPlatforms(roof);
        return InstanceBytes();
    }

    private void Rails()
    {
        for (var z = -ValleyMap.Limit; z < ValleyMap.Limit; z += 100)
        {
            var a = (float)map.Track.Center(z) * .01f;
            var b = (float)map.Track.Center(z + 100) * .01f;
            var yaw = MathF.Atan2(b - a, 1);
            var half = MathF.Sqrt(1 + (b - a) * (b - a)) * .5f;
            var center = new Vector3((a + b) * .5f, 0, z * .01f + .5f);
            Box(center + Vector3.UnitY * .012f, new(1.44f, .035f, half + .002f), new(.39f, .38f, .34f), yaw, material: Surface.Ballast);
            Box(center + Vector3.UnitY * .074f, new(1.16f, .047f, .13f), Timber, yaw, material: Surface.Timber);
            foreach (var side in new[] { -.73f, .73f })
            {
                var rail = center + Rotate(new(side, 0, 0), yaw);
                Box(rail + Vector3.UnitY * .124f, new(.153f, .01f, .097f), Iron, yaw, material: Surface.Metal);
                Box(rail + Vector3.UnitY * .14f, new(.09f, .018f, half), new(.40f, .25f, .16f), yaw, material: Surface.Rust);
                Box(rail + Vector3.UnitY * .20f, new(.026f, .052f, half), new(.42f, .29f, .22f), yaw, material: Surface.Rust);
                Box(rail + Vector3.UnitY * .269f, new(.047f, .021f, half), new(.64f, .65f, .63f), yaw, material: Surface.RailHead);
            }
        }
    }

    private byte[] RollingStock()
    {
        _instances.Clear();
        foreach (var car in map.Shelters.Where(s => s.IsRailcar)) Structure(car);
        _instances.AddRange(Train.SteamEngine.Hull());
        foreach (var lamp in _lanterns.Where(l => l.OnTrain)) _instances.AddRange(lamp.Housing());
        return InstanceBytes();
    }

    private void Structure(Shelter site)
    {
        var floor = site.FloorHeight * .01f;
        var height = site.WallHeight * .01f;
        var body = site.Kind switch
        {
            ShelterKind.Engine => new Vector3(.20f, .30f, .29f),
            ShelterKind.Coach => new(.45f, .29f, .19f),
            ShelterKind.Depot => new(.51f, .39f, .30f),
            ShelterKind.SignalBox => new(.64f, .60f, .44f),
            _ => new(.56f, .36f, .23f)
        };
        var siding = site.IsRailcar ? Surface.CoachPanel : Surface.Cladding;
        var trim = new Vector3(.72f, .60f, .42f);
        var b = site.Bounds;
        var width = (b.Right - b.Left) * .005f;
        var depth = (b.Front - b.Back) * .005f;
        var center = new Vector3(site.Center.X * .01f, floor, site.Center.Z * .01f);
        Floor(site, center, width, depth);
        foreach (var panel in site.Shell.Panels)
        {
            var wall = panel.Bounds;
            var middle = new Vector3((wall.Right + wall.Left) * .005f, floor, (wall.Front + wall.Back) * .005f);
            var half = new Vector3((wall.Right - wall.Left) * .005f, 0, (wall.Front - wall.Back) * .005f);
            var horizontal = half.X > half.Z;
            var axis = horizontal ? Vector3.UnitX : Vector3.UnitZ;
            var length = Math.Max(half.X, half.Z);
            var sill = panel.Sill * .01f;
            if (sill > 0)
                Box(middle + Vector3.UnitY * (sill * .5f), half + Vector3.UnitY * (sill * .5f), body, material: site.Kind == ShelterKind.Depot ? Surface.Masonry : siding);
            var crown = height - panel.CrownBase(site.WallHeight) * .01f;
            if (crown > 0)
            {
                Box(middle + Vector3.UnitY * (height - crown * .5f), half + Vector3.UnitY * (crown * .5f), body, material: siding);
                var post = horizontal ? new Vector3(.052f, (height - crown - sill) * .5f, half.Z) : new(half.X, (height - crown - sill) * .5f, .052f);
                Box(middle - axis * (length - .052f) + Vector3.UnitY * (sill + post.Y), post, trim, material: Surface.Timber);
            }
            if (panel.Wear > .48f && sill > 0)
            {
                for (var chip = 0; chip < 3; chip++)
                {
                    var splinter = .06f + .08f * MathF.Abs(MathF.Sin(wall.Left + wall.Front + chip));
                    var shape = horizontal ? new Vector3(length * .12f, splinter, .035f) : new(.035f, splinter, length * .12f);
                    Box(middle + axis * (chip - 1) * length * .55f + Vector3.UnitY * (sill + splinter * .78f), shape, body, taper: .08f, roll: .13f, material: siding);
                }
            }
        }
        var door = new Vector3(site.Door.X * .01f, floor + (height + 2.18f) * .5f, site.Door.Z * .01f);
        var inward = site.IsRailcar ? -Vector3.UnitX : -Vector3.UnitZ;
        var lintel = site.IsRailcar ? new Vector3(.06f, (height - 2.18f) * .5f, .75f) : new(.75f, (height - 2.18f) * .5f, .06f);
        if (site.HasLintel)
            Box(door + inward * .06f, lintel, body, material: siding);
        var roofSite = RoofDefense.Sites(map).FirstOrDefault(candidate => candidate.Shelter == site);
        var covering = roofSite == null ? site.Shell.Roof : site.Shell.Roof
            .SelectMany(panel => CutOpening(panel.Bounds, Hatch(roofSite)).Select(part => panel with { Bounds = part }));
        foreach (var panel in covering)
        {
            var roof = panel.Bounds;
            var halfWidth = (roof.Right - roof.Left) * .005f;
            var underside = site.RoofUnderside(panel, (roof.Left + roof.Right) * .5f) * .01f;
            var slope = (site.RoofUnderside(panel, roof.Right) - site.RoofUnderside(panel, roof.Left)) / (roof.Right - roof.Left);
            var roofCenter = new Vector3((roof.Left + roof.Right) * .005f, floor + underside + .075f, (roof.Back + roof.Front) * .005f);
            Box(roofCenter, new(halfWidth, .075f, (roof.Front - roof.Back) * .005f), Iron, roll: slope, material: Surface.Roofing);
            foreach (var support in site.Shell.Panels.Where(p => p.Crown > 0 && p.Bounds.Overlaps(roof)))
            {
                var wall = support.Bounds;
                var left = Math.Max(roof.Left, wall.Left);
                var right = Math.Min(roof.Right, wall.Right);
                var back = Math.Max(roof.Back, wall.Back);
                var front = Math.Min(roof.Front, wall.Front);
                var x = (left + right) * .5f;
                var extension = (site.RoofUnderside(panel, x) - site.WallHeight) * .01f;
                if (extension <= 0) continue;
                Box(new(x * .01f, floor + height + extension * .5f, (back + front) * .005f),
                    new(Math.Min(.05f, (right - left) * .004f), extension * .5f, Math.Min(.05f, (front - back) * .004f)), trim, material: Surface.Timber);
            }
        }
        if (roofSite == null && site.Kind == ShelterKind.Cottage && site.HasRoof(site.Center.Offset(width * 54, depth * 34)))
            Box(center + new Vector3(width * .54f, height + .85f, depth * .34f), new(.24f, .72f, .27f), Timber, material: Surface.Masonry);
        if (roofSite == null && site.Kind == ShelterKind.SignalBox && site.HasRoof(site.Center))
        {
            Box(center + Vector3.UnitY * (height + 1.6f), new(.065f, 1.6f, .065f), Iron);
            Box(center + Vector3.UnitY * (height + 2.75f), new(.85f, .045f, .055f), Iron);
        }
        if (site == map.FreightCar)
        {
            var shelf = center + new Vector3(-.77f, .78f, 0);
            Box(shelf - new Vector3(.025f, 0, 0), new(.415f, RackTop - .78f, 1.77f), Timber, material: Surface.Timber);
            Box(shelf + new Vector3(.415f, 0, 0), new(.025f, RackTop - .78f, 1.77f), new(.86f, .57f, .23f));
            foreach (var end in new[] { -1.65f, 1.65f })
                Box(shelf + new Vector3(0, -.39f, end), new(.35f, .39f, .045f), Iron);
        }
        if (!site.IsRailcar) return;
        foreach (var end in new[] { -depth * .65f, depth * .65f })
            Box(center + new Vector3(0, -.19f, end), new(width * .86f, .17f, .27f), Iron, material: Surface.Metal);
        if (site.Kind == ShelterKind.Engine)
        {
            if (site.HasRoof(site.Center.Offset(0, 86)))
                Box(center + new Vector3(0, height + .63f, .86f), new(.23f, .48f, .23f), Iron, material: Surface.Metal);
            var front = center + Vector3.UnitZ * depth;
            Box(front + new Vector3(0, -.02f, .13f), new(width * .94f, .105f, .17f), new(.53f, .25f, .16f), material: Surface.Rust);
            foreach (var side in new[] { -1, 1 })
            {
                Box(front + new Vector3(side * .92f, .72f, .08f), new(.16f, .16f, .105f), Iron);
                Box(front + new Vector3(side * .92f, .72f, .2f), new(.11f, .11f, .035f), new(1, .83f, .48f));
            }
        }
    }

    private void Floor(Shelter site, Vector3 center, float width, float depth)
    {
        var timber = site.Kind == ShelterKind.Depot ? new Vector3(.43f, .35f, .26f) : new(.56f, .44f, .31f);
        Box(center - Vector3.UnitY * .12f, new(width, .08f, depth), Timber * .65f);
        var rows = (int)MathF.Ceiling(depth * 2 / .26f);
        var pitch = depth * 2 / rows;
        var random = new Random(site.Center.X ^ (site.Center.Z << 8));
        for (var row = 0; row < rows; row++)
        {
            var z = (row + .5f) * pitch - depth;
            var left = -width;
            while (left < width)
            {
                var end = left + 1.85f + random.NextSingle() * 1.25f;
                if (end > width - .6f) end = width;
                var color = timber * (.91f + .16f * random.NextSingle());
                Box(center + new Vector3((left + end) * .5f, -.02f, z), new((end - left) * .5f - .003f, .02f, pitch * .5f - .003f), color, material: Surface.Timber);
                left = end;
            }
        }
    }

    private byte[] InstanceBytes() => MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_instances)).ToArray();

    private static void CopyPose(List<Instance> instances, ref byte[] buffer)
    {
        var pose = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(instances));
        if (buffer.Length != pose.Length) buffer = new byte[pose.Length];
        pose.CopyTo(buffer);
    }
}
