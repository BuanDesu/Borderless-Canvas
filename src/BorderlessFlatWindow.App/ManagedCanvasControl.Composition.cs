using BorderlessFlatWindow.Application;
using BorderlessFlatWindow.Application.Discovery;
using BorderlessFlatWindow.Application.Displays;
using BorderlessFlatWindow.Application.Management;
using BorderlessFlatWindow.Application.Navigation;
using BorderlessFlatWindow.Core.Canvas;
using BorderlessFlatWindow.Core.Geometry;
using BorderlessFlatWindow.Windows;
using BorderlessFlatWindow.Windows.Preferences;

namespace BorderlessFlatWindow.App;

internal sealed partial class ManagedCanvasControl
{
    private readonly ContextMenuStrip compositionMenu = new();
    private readonly System.Windows.Forms.Timer compositionSave = new() { Interval = 350 };
    private JsonTilingStore? tilingStore;
    private Dictionary<string, TilingRegion> tilings = new(StringComparer.Ordinal);
    private NativeWindowIdentity[] publishedThrowTargets = [];
    private IReadOnlyDictionary<string, CanvasPage> lastSavedPages = new Dictionary<string, CanvasPage>();
    private bool lastSavedPaging, tilingWriteDisabled;
    private string? tilingWarning;
    private PageWheelBurst? pageWheel;
    private sealed record PageWheelBurst(string Display, bool Horizontal, int Direction, DateTimeOffset At, int Remainder, bool Turned);

    private void InitializeComposition(string? path)
    {
        compositionSave.Tick += (_, _) => SaveComposition();
        automaticTilingTimer.Tick += (_, _) => RunAutomaticTiling();
        if (path is null) return;
        tilingStore = new(path);
        try
        {
            tilings = tilingStore.Load();
            lastSavedPages = tilingStore.Pages;
            lastSavedPaging = tilingStore.Paging;
        }
        catch (Exception error) when (Expected(error))
        {
            tilingWriteDisabled = true;
            tilingWarning = "构图设置无法读取。原文件保留，本次可临时编辑。";
        }
    }

    private void AttachCompositionSession(ManagedCanvasSession owner)
    {
        owner.RestorePaging(lastSavedPaging, lastSavedPages);
        owner.ArrangementPublished += OnCompositionArrangement;
        owner.ExternalPlacementPublished += OnExternalPlacementPublished;
        owner.PrepareNativeCanvasTransfer = (plan, id) => PrepareCanvasTransfer(owner, plan, id);
        AttachTitleStackSession(owner);
        pendingTiling = null;
        tilingUndo = null;
        floatingWindows.Clear();
        automaticReflows.Clear();
        retryAutomaticTilingAt = default;
        lastTilingTopology = null;
        applicationMatches.Clear();
        pageWheel = null;
    }

    private void RefreshCompositionState(bool available)
    {
        if (session is not { } owner) return;
        if (throwGesture is not null && (!available || HasOverviewWork || !owner.HasExplicitThrow)) CancelThrowGesture();
        if (deferredThrowEnd is { } release && !owner.HasPending && !owner.HasPageTransition && !owner.IsBusy)
        {
            deferredThrowEnd = null;
            HandleThrowInput(release, DateTimeOffset.UtcNow);
        }
        if (pendingTiling is not null && !owner.HasPending) pendingTiling = null;
        if (owner.IsRunning && !owner.HasPending && !owner.HasPageTransition) SynchronizeCanvasTilings(owner);
        var targets = available && globalInput is not null ? owner.ThrowCandidates() : [];
        if (globalInput is not null && !publishedThrowTargets.SequenceEqual(targets))
        {
            publishedThrowTargets = targets.ToArray();
            globalInput.SetThrowTargets(publishedThrowTargets);
        }
        RefreshCompositionView();
        RefreshOperationWheelState(available);
        ScheduleAutomaticTiling();
    }

    private string compositionLabelText = "构图 · 自由画布";
    internal string CompositionLabelText => compositionLabelText;
    internal bool IsPagingMode => session is { } owner ? owner.Workspace.Paging : lastSavedPaging;

    internal void SetCompositionPaging(bool paging)
    {
        if (!CanUsePanelCommands || IsDisposed || Disposing) return;
        if (session is { IsRunning: true })
        {
            ChangeCompositionMode(paging);
            return;
        }
        EndNavigationForEditing();
        lastSavedPaging = paging;
        session?.RestorePaging(paging, lastSavedPages);
        try
        {
            if (tilingStore is not null && !tilingWriteDisabled)
                tilingStore.Save(tilings, paging, lastSavedPages);
        }
        catch (Exception error) when (Expected(error))
        {
            tilingWriteDisabled = true;
            tilingWarning = "本次构图修改仍保留在会话中。写入本地布局失败，已有文件保留。";
        }
        compositionLabelText = paging ? "构图 · 无限翻页" : "构图 · 自由画布";
        InvalidateOverviewPreparation();
        RefreshState();
    }

    private void RefreshCompositionView()
    {
        if (session is not { } owner) return;
        var display = owner.ActiveDisplay;
        var region = CurrentTiling(owner, display);
        var page = owner.Workspace.IsPaged(display) ? owner.Workspace.PageFor(display) : (CanvasPage?)null;
        compositionLabelText = page is { } coordinate ? region?.Region.Name is { Length: > 0 } name
                ? $"{name} · 页 {coordinate}" : $"构图 · 页 {coordinate}"
            : region?.Region.Enabled == true ? "构图 · 区域平铺" : "构图 · 自由画布";
        if (owner.IsRunning && !owner.HasPending && (owner.Workspace.Paging != lastSavedPaging
            || !SameSavedPages(owner.Workspace.SavedPages, lastSavedPages))) ScheduleCompositionSave();
    }

    private static bool SameSavedPages(IReadOnlyDictionary<string, CanvasPage> a, IReadOnlyDictionary<string, CanvasPage> b)
        => a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) && pair.Value == value);

    private void ScheduleCompositionSave()
    {
        if (tilingStore is null || tilingWriteDisabled) return;
        compositionSave.Stop();
        compositionSave.Start();
    }

    private void SaveComposition()
    {
        compositionSave.Stop();
        if (tilingStore is null || tilingWriteDisabled || session is not { } owner) return;
        if ((owner.HasPending || owner.HasPageTransition) && owner.IsRunning) { compositionSave.Start(); return; }
        try
        {
            var pages = owner.Workspace.SavedPages;
            tilingStore.Save(tilings, owner.Workspace.Paging, pages);
            lastSavedPages = pages;
            lastSavedPaging = owner.Workspace.Paging;
        }
        catch (Exception error) when (Expected(error))
        {
            tilingWriteDisabled = true;
            tilingWarning = "本次构图修改仍保留在会话中。写入本地布局失败，已有文件保留。";
            if (!IsDisposed && !Disposing) RefreshState();
        }
    }

    private void DisposeComposition()
    {
        CancelThrowGesture();
        SaveComposition();
        compositionSave.Dispose();
        automaticTilingTimer.Dispose();
        compositionMenu.Dispose();
        tilingStore?.Dispose();
        DisposeThrowPresentation();
        DisposeNativeDragPresentation();
    }

    private void MoveCompositionPad(PointD delta)
    {
        if (session is not { IsRunning: true } owner) return;
        var now = DateTimeOffset.UtcNow;
        if (owner.Workspace.IsPaged(owner.ActiveDisplay)) TurnCompositionPage(Math.Sign(delta.X), Math.Sign(delta.Y), now);
        else owner.Navigate(owner.Workspace.Camera.Position + delta, now);
    }

    private bool HandleCompositionInput(NavigationInput input, DateTimeOffset at)
    {
        if (input.Kind is NavigationInputKind.ThrowStart or NavigationInputKind.ThrowMove or NavigationInputKind.ThrowEnd or NavigationInputKind.ThrowCancel)
        {
            HandleThrowInput(input, at);
            return true;
        }
        if (input.Kind == NavigationInputKind.Exit && throwGesture is not null) CancelThrowGesture();
        var direction = input.Kind switch
        {
            NavigationInputKind.PageLeft => new Point(-1, 0), NavigationInputKind.PageRight => new Point(1, 0),
            NavigationInputKind.PageUp => new Point(0, -1), NavigationInputKind.PageDown => new Point(0, 1), _ => Point.Empty
        };
        if (direction != Point.Empty)
        {
            if (SelectInputDisplay(input.ScreenAnchor, at)) TurnCompositionPage(direction.X, direction.Y, at);
            return true;
        }
        if (input.Kind is not (NavigationInputKind.Wheel or NavigationInputKind.HorizontalWheel) || session is not { } owner) return false;
        if (!SelectInputDisplay(input.ScreenAnchor, at)) return true;
        if (!owner.Workspace.IsPaged(owner.ActiveDisplay)) return false;
        var horizontal = input.Shift || input.Kind == NavigationInputKind.HorizontalWheel;
        var delta = input.Kind == NavigationInputKind.HorizontalWheel ? input.WheelDelta : -input.WheelDelta;
        if (delta == 0) return true;
        var sign = Math.Sign(delta);
        var monitor = owner.ActiveDisplay.Identity;
        var prior = pageWheel;
        if (prior is not null && (prior.Display != monitor || prior.Horizontal != horizontal || prior.Direction != sign
            || at - prior.At >= TimeSpan.FromMilliseconds(260))) prior = null;
        // Full notches remain discrete. Precision scroll packets spend one accumulated notch per burst.
        var magnitude = (int)Math.Min(int.MaxValue, Math.Abs((long)delta));
        var discrete = magnitude >= 120 && magnitude % 120 == 0 && prior is null;
        var total = Math.Min(120, (prior?.Remainder ?? 0) + Math.Min(120, magnitude));
        if (discrete || total >= 120 && prior?.Turned != true)
        {
            var accepted = TurnCompositionPage(horizontal ? sign : 0, horizontal ? 0 : sign, at);
            pageWheel = discrete ? null : new(monitor, horizontal, sign, at, total, accepted);
        }
        else pageWheel = new(monitor, horizontal, sign, at, total, prior?.Turned == true);
        return true;
    }

    private bool TurnCompositionPage(int dx, int dy, DateTimeOffset now)
    {
        if (session is not { IsRunning: true } owner || GlobalInputBlocked) return false;
        if (!owner.Workspace.IsPaged(owner.ActiveDisplay))
        {
            notice = owner.Workspace.Paging ? "当前屏幕保持自由画布。" : "请在构图工作台开启翻页模式。";
            RefreshState();
            return false;
        }
        gestures?.End(now);
        var applied = owner.TurnPage(dx, dy, DateTimeOffset.UtcNow,
            animate: overviewAnimation.Checked && System.Windows.SystemParameters.ClientAreaAnimation);
        if (applied)
        {
            if (owner.HasPageTransition) navigationTimer.Start();
            var direction = dx < 0 ? "←" : dx > 0 ? "→" : dy < 0 ? "↑" : "↓";
            ShowCompositionFeedback(direction + "  " + PageCaption(owner, owner.ActiveDisplay, owner.PageTransitionTarget), owner.ActiveDisplay);
        }
        return applied;
    }

    private string PageCaption(ManagedCanvasSession owner, DisplayMonitor monitor, CanvasPage? target = null)
    {
        var coordinate = target ?? owner.Workspace.PageFor(monitor);
        var name = tilings.GetValueOrDefault(coordinate.Key)?.Name;
        return string.IsNullOrWhiteSpace(name) ? $"页 {coordinate}" : $"{name} · {coordinate}";
    }

    private void ShowCompositionMenu()
    {
        if (session is not { } owner || !CanArrange) return;
        var pointer = Cursor.Position;
        SelectInputDisplay(new PointD(pointer.X, pointer.Y), DateTimeOffset.UtcNow);
        var display = owner.ActiveDisplay;
        var current = CurrentTiling(owner, display);
        var paging = owner.Workspace.Paging;
        var paged = owner.Workspace.IsPaged(display);
        foreach (ToolStripItem item in compositionMenu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
        compositionMenu.Items.Clear();
        void Add(string label, Action action, bool enabled = true)
        {
            var item = compositionMenu.Items.Add(label, null, (_, _) =>
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke(action);
            });
            item.Enabled = enabled;
        }
        Add(paging ? "切回自由画布" : "开启无限翻页", () => ChangeCompositionMode(!paging));
        Add(current?.Region.Enabled == true ? "关闭本区域自动平铺" : "开启本区域自动平铺", ToggleCurrentTiling);
        if (current is { } view)
            Add(view.Region.Strategy == AutomaticTilingStrategy.RecursiveHalves ? "改用固定主窗＋堆叠" : "改用递归对半",
                () => ToggleAutomaticStrategy(view));
        if (savedGroupPath is not null && File.Exists(savedGroupPath)) Add("应用已保存窗口组…", () => ApplySavedWindowGroup(display));
        Add("投放窗口…", ShowThrowDestination);
        Add("撤销构图", UndoComposition, tilingUndo is not null || owner.CanUndoArrangement);
        compositionMenu.Items.Add(new ToolStripSeparator());
        if (paged)
        {
            Add("命名当前页…", NameCurrentPage);
            Add($"向左翻页  {GlobalNavigationInput.Describe(preferredBindings.PageLeft)}", () => MoveCompositionPad(new(-1, 0)));
            Add($"向右翻页  {GlobalNavigationInput.Describe(preferredBindings.PageRight)}", () => MoveCompositionPad(new(1, 0)));
            Add($"向上翻页  {GlobalNavigationInput.Describe(preferredBindings.PageUp)}", () => MoveCompositionPad(new(0, -1)));
            Add($"向下翻页  {GlobalNavigationInput.Describe(preferredBindings.PageDown)}", () => MoveCompositionPad(new(0, 1)));
        }
        if (tilingWarning is { } warning) compositionMenu.Items.Add(warning).Enabled = false;
        RhineMenuRenderer.Style(compositionMenu);
        compositionMenu.Show(pointer);
    }

    private void ChangeCompositionMode(bool paging)
    {
        if (session is not { } owner || !CanArrange) return;
        EndNavigationForEditing();
        if (!owner.SetPaging(paging, DateTimeOffset.UtcNow)) { notice = owner.Message; RefreshState(); return; }
        BorderlessFlatWindow.Presentation.Audio.RhineAudioEngine.Play(BorderlessFlatWindow.Presentation.Audio.RhineAudioCue.Lock);
        pageWheel = null;
        ScheduleCompositionSave();
        InvalidateOverviewPreparation();
        RefreshState();
    }
}
