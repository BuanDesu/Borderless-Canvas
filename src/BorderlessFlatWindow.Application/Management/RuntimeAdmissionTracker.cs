using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;

namespace BorderlessFlatWindow.Application.Management;

/// <summary>Auto admission excludes the pre-existing desktop and waits for new windows to settle.</summary>
public sealed class RuntimeAdmissionTracker
{
    public static readonly TimeSpan StabilityDelay = TimeSpan.FromMilliseconds(200);
    private readonly Dictionary<nint, NativeWindowIdentity?> baseline = [];
    private readonly Dictionary<Guid, Pending> pending = [];
    private bool includeExisting;
    private long nextSequence;
    private sealed record Pending(InspectedWindow Entry, DateTimeOffset Since, long Sequence);
    public IReadOnlyList<nint> PendingHandles => pending.Values.Select(value => value.Entry.Observation.Handle).Distinct().ToArray();
    public void Reset(WindowCatalogSnapshot snapshot, bool includeExisting = false)
    {
        this.includeExisting = includeExisting;
        nextSequence = 0;
        pending.Clear(); baseline.Clear();
        foreach (var entry in snapshot.Entries) baseline[entry.Observation.Handle] = entry.Observation.Identity;
    }
    public void ForgetDestroyed(nint handle)
    {
        baseline.Remove(handle);
        foreach (var id in pending.Where(item => item.Value.Entry.Observation.Handle == handle).Select(item => item.Key).ToArray())
            pending.Remove(id);
    }
    public void Observe(WindowCatalogSnapshot snapshot, IReadOnlySet<Guid> managedIds, DisplayLayout layout, DateTimeOffset now, IReadOnlySet<NativeWindowIdentity>? excluded = null)
    {
        var eligible = snapshot.Entries.Where(entry => entry.Id is { } id && !managedIds.Contains(id)
            && entry.Observation.Identity is { IsValid: true } && entry.Observation.Bounds is not null
            && ! (excluded?.Contains(entry.Observation.Identity!.Value) == true)
            && ManagedCanvasSession.Unsupported(entry, layout) is null
            && (includeExisting || !baseline.TryGetValue(entry.Observation.Handle, out var original) || original is not null && original != entry.Observation.Identity)).ToArray();
        var ids = eligible.Select(entry => entry.Id!.Value).ToHashSet();
        foreach (var id in pending.Keys.Where(id => !ids.Contains(id)).ToArray()) pending.Remove(id);
        foreach (var entry in eligible)
        {
            var id = entry.Id!.Value;
            if (!pending.TryGetValue(id, out var before) || before.Entry.Observation.Identity != entry.Observation.Identity)
                pending[id] = new(entry, now, nextSequence++);
            else pending[id] = before with
            {
                Entry = entry,
                Since = before.Entry.Observation.Bounds == entry.Observation.Bounds ? before.Since : now
            };
        }
    }
    public IReadOnlyList<InspectedWindow> Ready(DateTimeOffset now) => pending.Values.Where(value => now - value.Since >= StabilityDelay)
        .OrderBy(value => value.Sequence).Select(value => value.Entry).ToArray();
}
