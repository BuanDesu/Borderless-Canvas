using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Core.Geometry;
using System.Buffers.Binary;

namespace BorderlessFlatWindow.Application.Recovery;

/// <summary>Raw WINDOWPLACEMENT workspace coordinates. Never feed these to SetWindowPos.</summary>
public sealed record SavedWindowPlacement(uint Flags, uint ShowCommand, int MinX, int MinY, int MaxX, int MaxY,
    int Left, int Top, int Right, int Bottom)
{
    public bool IsValid => (Flags & ~3u) == 0 && ShowCommand is 1 or 2 or 3
        && Right > Left && Bottom > Top && (long)Right - Left <= int.MaxValue && (long)Bottom - Top <= int.MaxValue;
}

/// <summary>A captured native window region. A null payload represents the default, unshaped window.</summary>
public sealed record SavedWindowRegion(string? Data)
{
    public const int MaximumBytes = 32 + 16 * 2048;

    public bool IsValid()
    {
        if (Data is null) return true;
        if (Data.Length > ((MaximumBytes + 2) / 3) * 4) return false;
        try { return IsValidData(Convert.FromBase64String(Data)); }
        catch (FormatException) { return false; }
    }

    public static bool IsValidData(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 32 || bytes.Length > MaximumBytes
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 32
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 1) return false;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
        var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
        if (16L * count != bytes.Length - 32 || size != bytes.Length - 32) return false;
        for (var offset = 32; offset < bytes.Length; offset += 16)
        {
            var left = BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
            var top = BinaryPrimitives.ReadInt32LittleEndian(bytes[(offset + 4)..]);
            var right = BinaryPrimitives.ReadInt32LittleEndian(bytes[(offset + 8)..]);
            var bottom = BinaryPrimitives.ReadInt32LittleEndian(bytes[(offset + 12)..]);
            if (left >= right || top >= bottom || left < -0x3ffffff || top < -0x3ffffff
                || right > 0x3ffffff || bottom > 0x3ffffff) return false;
        }
        return true;
    }
}

public sealed record OriginalWindowState(SavedWindowPlacement Placement, PixelRect PhysicalBounds, SavedWindowRegion? Region = null,
    bool VisibilityManaged = false);
public sealed record RecoveryEntry(Guid Id, NativeWindowIdentity Identity, OriginalWindowState Original,
    int Marker, bool Armed);

public sealed record RecoveryJournal(Guid SessionId, long Revision, IReadOnlyList<RecoveryEntry> Entries)
{
    public const int CurrentVersion = 1;
    public string MarkerName => $"BorderlessFlatWindow.Recovery.{SessionId:N}";
    public static RecoveryJournal Empty() => new(Guid.NewGuid(), 0, Array.Empty<RecoveryEntry>());
    public RecoveryJournal WithEntries(IEnumerable<RecoveryEntry> entries) =>
        new(SessionId, checked(Revision + 1), Array.AsReadOnly(entries.ToArray()));

    public void Validate()
    {
        if (SessionId == Guid.Empty || Revision < 0 || Entries is null || Entries.Count > 10000
            || Entries.Any(entry => entry is null || entry.Id == Guid.Empty || !entry.Identity.IsValid
                || entry.Marker <= 0 || entry.Original is null || entry.Original.Placement is null
                || !entry.Original.Placement.IsValid || !entry.Original.PhysicalBounds.IsValid
                || entry.Original.VisibilityManaged && !entry.Armed
                || entry.Original.Region is { } region && (!entry.Armed || !region.IsValid()))
            || Entries.Select(entry => entry.Id).Distinct().Count() != Entries.Count
            || Entries.Select(entry => entry.Identity.Handle).Distinct().Count() != Entries.Count)
            throw new InvalidDataException("Invalid recovery journal; no window operation is allowed.");
    }
}

public enum RecoveryOutcome { Restored, ReleasedUnarmed, SkippedClosedOrReused, Failed }
public sealed record RecoveryResult(Guid EntryId, RecoveryOutcome Outcome, string Detail)
{
    public bool IsTerminal => Outcome != RecoveryOutcome.Failed;
}
public sealed record RecoveryReport(IReadOnlyList<RecoveryResult> Results, int Remaining)
{
    public bool IsComplete => Remaining == 0;
}

/// <summary>A store instance holds an exclusive lease until Dispose, shared by manager and recovery CLI.</summary>
public interface IRecoveryJournalStore : IDisposable
{
    RecoveryJournal? Load();
    void Save(RecoveryJournal journal);
}

public interface IRecoveryWindowPort
{
    OriginalWindowState Capture(NativeWindowIdentity identity);
    SavedWindowRegion CaptureWindowRegion(RecoveryEntry entry, string markerName)
        => throw new InvalidOperationException("The window port does not support capturing a native window region.");
    bool RestoreWindowRegion(RecoveryEntry entry, string markerName) => entry.Original.Region is null;
    void Mark(RecoveryEntry entry, string markerName);
    bool Matches(RecoveryEntry entry, string markerName);
    void RemoveMarker(RecoveryEntry entry, string markerName);
    RecoveryResult Restore(RecoveryEntry entry, string markerName);
}
