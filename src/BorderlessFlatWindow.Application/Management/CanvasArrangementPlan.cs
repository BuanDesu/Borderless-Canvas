using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;

namespace BorderlessFlatWindow.Application.Management;

/// <summary>Read-only preview bound to its management session and full source geometry.</summary>
public sealed class CanvasArrangementPlan
{
    internal CanvasArrangementPlan(object owner, IReadOnlyList<CanvasWindow> source, IReadOnlyList<CanvasWindow> targets, RectD region,
        PointD? layoutCamera = null, bool allowResize = false, string? layoutDisplay = null,
        IReadOnlyDictionary<Guid, string>? previousDisplays = null, IReadOnlyDictionary<Guid, string>? targetDisplays = null,
        IReadOnlyDictionary<string, PointD>? expectedCameras = null, bool isTiling = false,
        WindowLayoutTemplate? template = null, IReadOnlyList<Guid?>? assignments = null,
        IReadOnlyDictionary<Guid, bool>? previousStackParking = null, IReadOnlyDictionary<Guid, bool>? targetStackParking = null)
    {
        Owner = owner; Source = Array.AsReadOnly(source.ToArray()); Targets = Array.AsReadOnly(targets.ToArray()); Region = region;
        LayoutCamera = layoutCamera; AllowResize = allowResize;
        LayoutDisplay = layoutDisplay; PreviousDisplays = previousDisplays;
        TargetDisplays = targetDisplays; ExpectedCameras = expectedCameras; IsTiling = isTiling;
        PreviousStackParking = previousStackParking; TargetStackParking = targetStackParking;
        Template = template; Assignments = assignments is null ? null : Array.AsReadOnly(assignments.ToArray());
        var ids = targets.Select(w => w.Id).ToHashSet(); Before = Array.AsReadOnly(source.Where(w => ids.Contains(w.Id)).ToArray());
        var byId = Before.ToDictionary(w => w.Id);
        ChangedCount = targets.Count(w => byId[w.Id].Bounds != w.Bounds || byId[w.Id].CanvasId != w.CanvasId
            || PreviousStackParking?.GetValueOrDefault(w.Id) != TargetStackParking?.GetValueOrDefault(w.Id));
    }
    internal object Owner { get; }
    internal IReadOnlyList<CanvasWindow> Source { get; }
    internal IReadOnlyList<CanvasWindow> Before { get; }
    internal PointD? LayoutCamera { get; }
    internal bool AllowResize { get; }
    internal string? LayoutDisplay { get; }
    internal IReadOnlyDictionary<Guid, string>? PreviousDisplays { get; }
    internal IReadOnlyDictionary<Guid, string>? TargetDisplays { get; }
    internal IReadOnlyDictionary<string, PointD>? ExpectedCameras { get; }
    internal bool IsTiling { get; }
    internal IReadOnlyDictionary<Guid, bool>? PreviousStackParking { get; }
    internal IReadOnlyDictionary<Guid, bool>? TargetStackParking { get; }
    public WindowLayoutTemplate? Template { get; }
    public IReadOnlyList<Guid?>? Assignments { get; }
    public IReadOnlyList<string?>? AssignmentMatches { get; private init; }
    public string? DisplayIdentity => LayoutDisplay;
    public IReadOnlyList<CanvasWindow> Targets { get; }
    public RectD Region { get; }
    public int ChangedCount { get; }
    public CanvasArrangementPlan WithAssignmentMatches(IReadOnlyList<string?> matches)
    {
        if (Assignments?.Count != matches.Count) throw new ArgumentException("应用匹配必须与布局槽位对应。", nameof(matches));
        return new(Owner, Source, Targets, Region, LayoutCamera, AllowResize, LayoutDisplay,
            PreviousDisplays, TargetDisplays, ExpectedCameras, IsTiling, Template, Assignments, PreviousStackParking, TargetStackParking)
        { AssignmentMatches = Array.AsReadOnly(matches.ToArray()) };
    }
    internal static bool Matches(IReadOnlyList<CanvasWindow> expected, IReadOnlyList<CanvasWindow> current, bool exactSet)
    {
        if (exactSet && expected.Count != current.Count) return false;
        var byId = current.ToDictionary(w => w.Id);
        return expected.All(w => byId.TryGetValue(w.Id, out var actual) && actual.Bounds == w.Bounds && actual.CanvasId == w.CanvasId);
    }
}
