using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using BorderlessFlatWindow.Windows.Recovery;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Core;

namespace BorderlessFlatWindow.App;

internal sealed partial class RecoveryDiagnosticsControl : UserControl
{
    private readonly string journalPath;
    private readonly Label summary = new() { Dock = DockStyle.Fill, Padding = new(14) };
    private readonly ChromeButton recover = new() { Text = "启动独立恢复程序", AutoSize = true, Enabled = false };
    private readonly ChromeButton refresh = new() { Text = "检查恢复日志", AutoSize = true };
    private bool running;
    private HashSet<Guid> inspectedRecoveryIds = [];
    internal bool RequiresAttention { get; private set; }
    internal bool IsRunning => running;
    internal event Action? StateChanged;
    internal event Action<RecoveryReport>? RecoveryCompleted;

    internal RecoveryDiagnosticsControl(string? journalPath = null)
    {
        this.journalPath = Path.GetFullPath(journalPath ?? JsonRecoveryJournalStore.DefaultPath);
        AccessibleName = ProductBrand.RecoveryTitle;
        var path = new TextBox { Dock = DockStyle.Top, ReadOnly = true, Text = this.journalPath, Height = 32, AccessibleName = "本地恢复日志路径" };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new(6) };
        actions.Controls.AddRange([refresh, recover]);
        refresh.Click += (_, _) => RefreshJournal();
        recover.Click += async (_, _) => await RecoverAsync();
        var hint = new WrapLabel
        {
            Dock = DockStyle.Bottom,
            Padding = new(14),
            Text = "独立恢复工具核验窗口身份和标记后，还原接管前的位置、尺寸和显示状态。待恢复的条目保留，可稍后重试。\n从便携包运行 Recover.cmd 即可独立恢复。Inspect-Recovery.cmd 只查看日志。"
        };
        Controls.Add(summary); Controls.Add(actions); Controls.Add(path); Controls.Add(hint);
    }

    internal int RefreshJournal()
    {
        if (running) return 0;
        try { return InspectJournal(); }
        finally { StateChanged?.Invoke(); }
    }
    private int InspectJournal()
    {
        RequiresAttention = false;
        inspectedRecoveryIds = [];
        recover.Enabled = false;
        if (!File.Exists(journalPath))
        {
            summary.Text = "没有待恢复日志。\n\n开始画布管理时会先保存每扇窗口的恢复记录。";
            return 0;
        }
        try
        {
            using var store = new JsonRecoveryJournalStore(journalPath);
            var journal = store.Load()!;
            inspectedRecoveryIds = journal.Entries.Select(entry => entry.Id).ToHashSet();
            recover.Enabled = journal.Entries.Count > 0;
            RequiresAttention = recover.Enabled;
            summary.Text = $"待处理记录：{journal.Entries.Count}，其中已完成接管登记：{journal.Entries.Count(entry => entry.Armed)}。\n\n"
                + "点击恢复会启动独立程序，已验证的旧会话窗口将回到原始位置；未完成登记的记录只清理标记。";
            return journal.Entries.Count;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            RequiresAttention = true;
            summary.Text = $"无法读取或日志正被使用；文件已保留。\n\n{exception.Message}";
            return 0;
        }
    }

    private async Task RecoverAsync()
    {
        if (running || !recover.Enabled) return;
        // Re-read before launch, and require the subprocess report to cover that exact batch.
        // A missing/deleted journal or an unrelated stale success response is not proof of recovery.
        InspectJournal();
        if (!recover.Enabled) { StateChanged?.Invoke(); return; }
        var expectedIds = inspectedRecoveryIds.ToHashSet();
        running = true; recover.Enabled = false; refresh.Enabled = false;
        summary.Text = "独立恢复程序正在处理；结果将在此显示。";
        StateChanged?.Invoke();
        try
        {
            var executable = FindRecoveryExecutable();
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("--journal"); start.ArgumentList.Add(journalPath);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动恢复程序。");
            var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var text = await output; var errors = await error;
            if (IsDisposed) return;
            if (process.ExitCode is 0 or 2)
            {
                var report = ParseReport(text, process.ExitCode, expectedIds);
                InspectJournal();
                var restored = report.Results.Count(item => item.Outcome == RecoveryOutcome.Restored);
                summary.Text = $"已恢复 {restored} 个窗口；剩余 {report.Remaining} 项。\n\n"
                    + string.Join("\n", report.Results.Select(item => item.Detail));
                if (report.IsComplete && !RequiresAttention) RecoveryCompleted?.Invoke(report);
            }
            else summary.Text = $"恢复未完成，日志已保留。\n\n{errors}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception
            or InvalidOperationException or JsonException)
        { if (!IsDisposed) summary.Text = $"恢复未完成，日志已保留。\n\n{exception.Message}"; }
        finally
        {
            running = false;
            if (!IsDisposed) { refresh.Enabled = true; StateChanged?.Invoke(); }
        }
    }

    internal static RecoveryReport ParseReport(string text, int exitCode, IReadOnlySet<Guid>? expectedIds = null)
    {
        var report = JsonSerializer.Deserialize<RecoveryReport>(text, new JsonSerializerOptions
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
        });
        if (exitCode is not (0 or 2) || report is not { Results: not null } || report.Remaining < 0
            || report.Results.Count > 10000 || (exitCode == 0) != report.IsComplete
            || report.Results.Any(item => item is null || item.EntryId == Guid.Empty || item.Detail is null || !Enum.IsDefined(item.Outcome))
            || report.Remaining != report.Results.Count(item => !item.IsTerminal)
            || report.Results.Select(item => item.EntryId).Distinct().Count() != report.Results.Count
            || report.IsComplete && report.Results.Any(item => !item.IsTerminal)
            || expectedIds is not null && !expectedIds.SetEquals(report.Results.Select(item => item.EntryId))) throw new JsonException("恢复结果不完整或记录批次已改变，未更改画布状态。");
        return report;
    }
    private static string FindRecoveryExecutable()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "BorderlessFlatWindow.Recovery.exe");
        if (File.Exists(adjacent)) return adjacent;
        var isolated = Path.Combine(AppContext.BaseDirectory, "tools", "recovery", "BorderlessFlatWindow.Recovery.exe");
        if (File.Exists(isolated)) return isolated;
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var development = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/BorderlessFlatWindow.Recovery/bin",
            configuration, "net10.0-windows", "BorderlessFlatWindow.Recovery.exe"));
        return File.Exists(development) ? development : throw new FileNotFoundException("请先构建整个解决方案，或把独立恢复程序放在应用旁边。");
    }
}
