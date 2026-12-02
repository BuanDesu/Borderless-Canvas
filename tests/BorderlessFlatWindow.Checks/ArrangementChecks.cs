using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

internal static class ArrangementChecks
{
    internal static IEnumerable<(string Name, Action Run)> Cases()
    {
        yield return ("Region tiling preserves native sizes, avoids fixed obstacles and is deterministic", Obstacles);
        yield return ("Region tiling extends beyond a small viewport rather than shrinking windows", Extension);
        yield return ("Region tiling handles negative, distant and oversized source geometry", Coordinates);
        yield return ("Region tiling rejects duplicate, missing, empty and nonrepresentable requests", Invalid);
        yield return ("Seeded mixed-size region layouts remain nonoverlapping across obstacle and row patterns", Stress);
        yield return ("Composition tree splits the focused long edge, swaps and collapses while carrying empty slots through reload", Composition);
        yield return ("Recursive automatic tiling alternates top and left even on an ultrawide region", RecursiveAutomaticTiling);
        yield return ("An automatic title stack reserves its exposed titles and overflows below the active window", AutomaticTitleStackLayout);
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static CanvasWindow Window(double x, double y, double w = 260, double h = 180) => new(Guid.NewGuid(), "Synthetic", new(new(x, y), new(w, h)));
    private static void Obstacles()
    {
        var source = new[] { Window(5, 5), Window(20, 5, 310, 220), Window(30, 70), Window(16, 16, 400, 330), Window(500, 100, 300, 400) };
        var ids = source.Take(3).Select(w => w.Id).ToArray();
        var region = new RectD(PointD.Zero, new(900, 600));
        Require(RegionTiling.TryPlan(source, ids, region, out var result) && result.Count == 3, "Plan failed.");
        Require(RegionTiling.TryPlan(source.Reverse(), ids.Reverse().ToArray(), region, out var reverse) && reverse.SequenceEqual(result), "Order changed plan.");
        foreach (var target in result)
        {
            Require(target.Bounds.Size == source.Single(w => w.Id == target.Id).Bounds.Size, "Resized window.");
            Require(result.Where(w => w.Id != target.Id).Concat(source.Skip(3)).All(w => !NearbyWindowPlacement.OverlapsWithGap(target.Bounds, w.Bounds)), "Overlap/gap lost.");
        }
    }
    private static void Extension()
    {
        var source = Enumerable.Range(0, 8).Select(i => Window(i * 10, 0)).ToArray();
        var area = new RectD(PointD.Zero, new(500, 200));
        Require(RegionTiling.TryPlan(source, source.Select(w => w.Id).ToArray(), area, out var result)
            && result.Last().Bounds.Bottom > area.Bottom && result.All(w => w.Bounds.Size == source[0].Bounds.Size)
            && result.Select(w => w.Bounds.Position.X).Distinct().Count() == 1, "Layout was compressed into viewport.");
    }
    private static void Coordinates()
    {
        foreach (var origin in new[] { new PointD(-5000, -3000), new(1e12, -1e12) })
        {
            var source = new[] { Window(origin.X, origin.Y, 1200, 500), Window(origin.X + 16, origin.Y + 16, 1300, 600) };
            Require(RegionTiling.TryPlan(source, [source[0].Id], new(origin, new(800, 400)), out var result)
                && result[0].Bounds.Size == source[0].Bounds.Size && !NearbyWindowPlacement.OverlapsWithGap(result[0].Bounds, source[1].Bounds), "Coordinate/oversized obstacle failed.");
        }
    }
    private static void Invalid()
    {
        var w = Window(0, 0); var area = new RectD(PointD.Zero, new(800, 600));
        Require(!RegionTiling.TryPlan([w], [], area, out _) && !RegionTiling.TryPlan([w], [w.Id, w.Id], area, out _)
            && !RegionTiling.TryPlan([w], [Guid.NewGuid()], area, out _) && !RegionTiling.TryPlan([w, w], [w.Id], area, out _)
            && !RegionTiling.TryPlan([w], [w.Id], default, out _)
            && !RegionTiling.TryPlan([w], [w.Id], new(new(1e300, 1e300), new(800, 600)), out _), "Invalid plan accepted.");
    }
    private static void Composition()
    {
        var area = new RectD(new(-1200, -800), new(1200, 800));
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var one = FibonacciTiling.Empty.Add(a, null, area);
        var three = one.Add(b, a, area).Add(c, b, area);
        Require(one.TryLayout(area, null, out var whole) && whole[a] == area
            && three.TryLayout(area, null, out var rectangular) && rectangular[a].Size == new SizeD(600, 800)
            && rectangular[b].Size == new SizeD(600, 400) && rectangular[c].Position == new PointD(-600, -400),
            "Initial focus and long-side splits changed.");
        var swapped = three.Drop(c, a, TileDrop.Center);
        Require(swapped.TryLayout(area, null, out var afterSwap) && afterSwap[c].Position == area.Position
            && swapped.Remove(b).TryLayout(area, null, out var collapsed) && collapsed[a].Size == new SizeD(600, 800),
            "Swap or close failed to preserve the intended split topology.");
        var divider = three.FindDivider(area, new(-600, -620))!;
        var resized = three.MoveDivider(divider, new(-750, -620));
        Require(!resized.TryLayout(area, new Dictionary<Guid, SizeD> { [a] = new(500, 300) }, out _)
            && three.TryLayout(area, null, out var stillBefore) && stillBefore[a].Size.Width == 600,
            "A rejected divider preview affected the published tree.");
        var saved = swapped.ExportShape();
        var reload = FibonacciTiling.FromShape(saved);
        Require(reload.ExportShape().SequenceEqual(saved) && reload.WindowIds.Count() == 0 && reload.EmptySlots.Count() == 3,
            "Only the shape and empty slot identifiers should survive reopening.");
    }

    private static void RecursiveAutomaticTiling()
    {
        var area = new RectD(new(-4000, -200), new(4000, 1600));
        var members = Enumerable.Range(0, 5).Select(_ => new AutomaticTileMember(Guid.NewGuid(), null)).ToArray();
        var expected = new RectD[]
        {
            new(new(-4000, -200), new(2000, 1600)),
            new(new(-2000, -200), new(2000, 800)),
            new(new(-2000, 600), new(1000, 800)),
            new(new(-1000, 600), new(1000, 400)),
            new(new(-1000, 1000), new(500, 400))
        };
        for (var count = 1; count <= members.Length; count++)
        {
            var plan = AutomaticTiling.Plan(area, AutomaticTilingStrategy.RecursiveHalves, members[..count]);
            Require(plan.TitleStack is null && plan.Placements.Select(item => item.Bounds).SequenceEqual(expected.Take(count)),
                "The cut changed with aspect ratio or moved an earlier window.");
        }
    }

    private static void AutomaticTitleStackLayout()
    {
        var area = new RectD(new(-800, 40), new(1600, 960));
        var members = Enumerable.Range(0, 32).Select(_ => new AutomaticTileMember(Guid.NewGuid(), new(240, 200))).ToArray();
        var tiled = AutomaticTiling.Plan(area, AutomaticTilingStrategy.MainAndStack, members[..4]);
        var layered = AutomaticTiling.Plan(area, AutomaticTilingStrategy.MainAndStack, members[..7], members[4].Window);
        var overflow = AutomaticTiling.Plan(area, AutomaticTilingStrategy.MainAndStack, members, members[^1].Window);
        Require(tiled.TitleStack is null && tiled.Placements.Skip(1).All(item => item.Bounds.Size.Height == 320),
            "Readable secondary windows did not keep equal heights.");
        Require(layered.TitleStack is { ExposedTitles: 6 } layers && layers.Windows.Count == 6,
            "Ordinary stacks did not keep their exposed titles.");
        Require(overflow.TitleStack is { } pile && pile.ExposedTitles >= 2 && pile.ExposedTitles < pile.Windows.Count,
            "Excess stack members did not leave room for horizontal overflow.");
        foreach (var plan in new[] { layered, overflow })
        {
            var stack = plan.TitleStack!;
            var active = plan.Placements.Skip(1).Single(tile => !tile.ParkInStack);
            Require(plan.Placements[0] == tiled.Placements[0] && active.Window == stack.ActiveWindow
                && active.Bounds.Bottom == stack.Titles.Position.Y && stack.Titles.Bottom == stack.Area.Bottom,
                "The selected window eclipsed its titles or displaced the main window.");
        }
    }

    private static void Stress()
    {
        var random = new Random(84731);
        for (var run = 0; run < 160; run++)
        {
            var source = Enumerable.Range(0, 24).Select(_ => Window(random.Next(-1000, 2400), random.Next(-700, 2800), random.Next(80, 1400), random.Next(80, 900))).ToArray();
            var ids = source.Take(12).Select(w => w.Id).ToArray(); var region = new RectD(new(-350, -200), new(random.Next(300, 1800), 700));
            Require(RegionTiling.TryPlan(source, ids, region, out var result), "Seeded plan failed.");
            Require(result.Count == ids.Length && result.All(w => w.Bounds.Size == source.Single(old => old.Id == w.Id).Bounds.Size), "Seeded selection/size changed.");
            foreach (var target in result)
                Require(result.Where(w => w.Id != target.Id).Concat(source.Skip(12)).All(w => !NearbyWindowPlacement.OverlapsWithGap(target.Bounds, w.Bounds)), "Seeded overlap found.");
        }
    }
}
