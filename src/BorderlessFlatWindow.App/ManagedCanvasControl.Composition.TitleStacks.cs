using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private sealed record TitleStackSelection(ManagedCanvasSession Owner, string Region, Guid Window, string? Display,
        bool Activate, nint Foreground);

    private readonly Dictionary<(string Region, string Display), TileTitleRail> titleRails = [];
    private TitleStackSelection? queuedTitleSelection, confirmedTitleSelection;
    private (CanvasArrangementPlan Plan, TitleStackSelection Selection)? titleSelectionCommit;
    private bool titleSelectionScheduled;

    private void AttachTitleStackSession(ManagedCanvasSession owner)
    {
        CloseTitleStacks();
        queuedTitleSelection = confirmedTitleSelection = null;
        titleSelectionCommit = null;
        owner.StackActivationRequested += (id, activate) => QueueTitleSelection(owner, id, activate);
        owner.ArrangementPublished += (plan, undone) =>
        {
            if (undone || titleSelectionCommit is not { } commit || !ReferenceEquals(plan, commit.Plan)) return;
            titleSelectionCommit = null;
            if (queuedTitleSelection is null) confirmedTitleSelection = commit.Selection;
            ScheduleTitleSelection();
        };
    }

    private void RefreshTitleStacks()
    {
        if (session is not { IsRunning: true } owner)
        {
            queuedTitleSelection = confirmedTitleSelection = null;
            titleSelectionCommit = null;
            CloseTitleStacks();
            return;
        }
        if (!owner.HasPending && !owner.IsBusy) titleSelectionCommit = null;
        ScheduleTitleSelection();
        if (!IsHandleCreated || IsDisposed || Disposing || GlobalInputBlocked || HasOverviewWork
            || touchNavigation is not null || globalInput?.State.Crosshair == true
            || FindForm() is MainForm { IsTransparentFixture: true }
            || owner.HasPageTransition || owner.HasNativeDrag || owner.HasExplicitThrow || layout is null)
        { CloseTitleStacks(); return; }

        var visible = new HashSet<(string Region, string Display)>();
        var foreground = WindowEventListener.ForegroundWindow;
        var foregroundEntry = lastSnapshot?.Entries.FirstOrDefault(entry => entry.Observation.Handle == foreground);
        var ordinaryForeground = foregroundEntry?.Id is { } foregroundId && !foregroundEntry.Observation.IsMaximized
            && owner.FullscreenPage(foregroundId) is null;
        var animate = overviewAnimation.Checked && System.Windows.SystemParameters.ClientAreaAnimation && !SystemInformation.HighContrast;
        IReadOnlyDictionary<Guid, string>? titles = null;
        foreach (var (key, region) in tilings)
        {
            if (!region.Enabled || region.TitleStack is not { } stack) continue;
            var isPage = CanvasPage.TryParseKey(key, out var page);
            if (isPage ? !owner.Workspace.Paging : region.Area is null) continue;
            foreach (var monitor in layout.Monitors)
            {
                if (isPage && (!owner.Workspace.IsPaged(monitor) || owner.Workspace.PageFor(monitor) != page)
                    || !isPage && owner.Workspace.IsPaged(monitor)) continue;
                var mapper = owner.Workspace.MapperFor(monitor);
                if (!mapper.TryProjectWindow(stack.Titles, out var projected) || ClipToWork(projected, monitor) is not { } bounds
                    || bounds.Width < 24 || bounds.Height < 12 || !mapper.TryProjectWindow(stack.Area, out var projectedArea)
                    || ClipToWork(projectedArea, monitor) is not { } area) continue;
                titles ??= owner.Workspace.Windows.ToDictionary(window => window.Id, window => window.Title);
                var tabs = stack.Windows.Where(id => titles.ContainsKey(id) && region.Layout.Contains(id))
                    .Select(id => owner.TryGetIdentity(id, out var window) ? new TileTitleRail.Tab(id, titles[id], window) : null)
                    .OfType<TileTitleRail.Tab>().ToArray();
                if (tabs.Length < 2) continue;

                var railKey = (key, monitor.Identity);
                visible.Add(railKey);
                if (!titleRails.TryGetValue(railKey, out var rail))
                    titleRails.Add(railKey, rail = new(id => QueueTitleSelection(owner, id, true, key, monitor.Identity), ApplicationIcon));
                rail.Present(bounds, area, monitor.EffectiveDpi ?? 96, tabs, stack.ActiveWindow, stack.ExposedTitles, animate,
                    aboveActiveWindow: ordinaryForeground && tabs.Any(tab => tab.Identity.Handle == foreground),
                    workArea: monitor.WorkArea);
            }
        }
        foreach (var key in titleRails.Keys.Where(key => !visible.Contains(key)).ToArray())
        { titleRails[key].Dispose(); titleRails.Remove(key); }
    }

    private void CloseTitleStacks()
    {
        foreach (var rail in titleRails.Values) rail.Dispose();
        titleRails.Clear();
    }

    private bool QueueTitleSelection(ManagedCanvasSession owner, Guid id, bool activate, string? regionKey = null, string? display = null)
    {
        if (!ReferenceEquals(owner, session) || !owner.IsRunning || !IsHandleCreated || Disposing || IsDisposed) return false;
        var key = regionKey ?? tilings.FirstOrDefault(pair => pair.Value.Enabled && pair.Value.TitleStack?.Windows.Contains(id) == true).Key;
        if (key is null || !tilings.TryGetValue(key, out var region) || !region.Enabled || region.TitleStack?.Windows.Contains(id) != true) return false;
        queuedTitleSelection = new(owner, key, id, display, activate, WindowEventListener.ForegroundWindow);
        confirmedTitleSelection = null;
        ScheduleTitleSelection();
        return true;
    }

    private void ScheduleTitleSelection()
    {
        if (titleSelectionScheduled || queuedTitleSelection is null && confirmedTitleSelection is null
            || !CanArrange || !IsHandleCreated || Disposing || IsDisposed) return;
        titleSelectionScheduled = true;
        BeginInvoke(() =>
        {
            titleSelectionScheduled = false;
            if (Disposing || IsDisposed || !CanArrange) return;
            if (queuedTitleSelection is not null) ApplyTitleSelection();
            else if (confirmedTitleSelection is { } confirmed)
            {
                confirmedTitleSelection = null;
                CompleteTitleSelection(confirmed);
            }
            RefreshState();
        });
    }

    private void ApplyTitleSelection()
    {
        if (queuedTitleSelection is not { } selection || !ReferenceEquals(selection.Owner, session)) return;
        queuedTitleSelection = null;
        var owner = selection.Owner;
        if (!tilings.TryGetValue(selection.Region, out var region) || !region.Enabled || region.TitleStack?.Windows.Contains(selection.Window) != true) return;
        if (!owner.GetLayoutCandidates().Any(window => window.Id == selection.Window))
        {
            if (!owner.Focus(selection.Window, DateTimeOffset.UtcNow, selection.Activate)) notice = owner.Message;
            return;
        }
        if (owner.RevealTilingWindow(selection.Window, selection.Display, DateTimeOffset.UtcNow) is not { } display) return;
        if (owner.HasPending) { queuedTitleSelection = selection with { Display = display }; return; }

        var next = CopyTilings();
        next[selection.Region] = region with { ActiveStackWindow = selection.Window };
        if (PreviewTreeEdit(owner, next, [selection.Region], destinationRegion: selection.Region,
            destinationDisplay: display, destinationWindow: selection.Window) is not { } edit) return;
        if (edit.Plan is { } plan) titleSelectionCommit = (plan, selection);
        if (!ApplyTreeEdit(edit)) { titleSelectionCommit = null; return; }
        if (edit.Plan is null) CompleteTitleSelection(selection);
    }

    private void CompleteTitleSelection(TitleStackSelection selection)
    {
        if (!selection.Activate || !ReferenceEquals(selection.Owner, session) || !CanArrange || queuedTitleSelection is not null) return;
        var foreground = WindowEventListener.ForegroundWindow;
        if (foreground != selection.Foreground
            && (!selection.Owner.TryGetIdentity(selection.Window, out var identity) || identity.Handle != foreground)) return;
        if (!selection.Owner.ActivateVisibleTilingWindow(selection.Window)) notice = selection.Owner.Message;
    }
}
