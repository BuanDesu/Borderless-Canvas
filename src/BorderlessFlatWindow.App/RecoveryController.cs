using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using BorderlessFlatWindow.Application.Recovery;
using BorderlessFlatWindow.Windows.Recovery;

namespace BorderlessFlatWindow.App;

internal sealed class RecoveryController
{
    private readonly string journalPath;
    private bool running;
    private bool disposed;
    private HashSet<Guid> inspectedRecoveryIds = [];

    internal string JournalPath => journalPath;
    internal string Summary { get; private set; } = "没有待恢复日志。\n\n开始画布管理时会先保存每扇窗口的恢复记录。";
    internal bool RequiresAttention { get; private set; }
    internal bool CanRecover { get; private set; }
    internal bool IsRunning => running;

    internal event Action? StateChanged;
    internal event Action<RecoveryReport>? RecoveryCompleted;

    internal RecoveryController(string? journalPath = null)
    {
        this.journalPath = Path.GetFullPath(journalPath ?? JsonRecoveryJournalStore.DefaultPath);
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
        CanRecover = false;
        if (!File.Exists(journalPath))
        {
            Summary = "没有待恢复日志。\n\n开始画布管理时会先保存每扇窗口的恢复记录。";
            return 0;
        }
        try
        {
            using var store = new JsonRecoveryJournalStore(journalPath);
            var journal = store.Load()!;
            inspectedRecoveryIds = journal.Entries.Select(entry => entry.Id).ToHashSet();
            CanRecover = journal.Entries.Count > 0;
            RequiresAttention = CanRecover;
            Summary = $"待处理记录：{journal.Entries.Count}，其中已完成接管登记：{journal.Entries.Count(entry => entry.Armed)}。\n\n"
                + "点击恢复会启动独立程序，已验证的旧会话窗口将回到原始位置；未完成登记的记录只清理标记。";
            return journal.Entries.Count;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            RequiresAttention = true;
            Summary = $"无法读取或日志正被使用；文件已保留。\n\n{exception.Message}";
            return 0;
        }
    }

    internal async Task RecoverAsync()
    {
        if (running || !CanRecover) return;
        InspectJournal();
        if (!CanRecover) { StateChanged?.Invoke(); return; }
        var expectedIds = inspectedRecoveryIds.ToHashSet();
        running = true; CanRecover = false;
        Summary = "独立恢复程序正在处理；结果将在此显示。";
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
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var text = await output; var errors = await error;
            if (disposed) return;
            if (process.ExitCode is 0 or 2)
            {
                var report = ParseReport(text, process.ExitCode, expectedIds);
                InspectJournal();
                var restored = report.Results.Count(item => item.Outcome == RecoveryOutcome.Restored);
                Summary = $"已恢复 {restored} 个窗口；剩余 {report.Remaining} 项。\n\n"
                    + string.Join("\n", report.Results.Select(item => item.Detail));
                if (report.IsComplete && !RequiresAttention) RecoveryCompleted?.Invoke(report);
            }
            else Summary = $"恢复未完成，日志已保留。\n\n{errors}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception
            or InvalidOperationException or JsonException)
        {
            if (!disposed) Summary = $"恢复未完成，日志已保留。\n\n{exception.Message}";
        }
        finally
        {
            running = false;
            if (!disposed) StateChanged?.Invoke();
        }
    }

    internal void MarkDisposed() => disposed = true;

    internal void CheckCorruptJournalSmoke()
    {
        const string fixture = "{intentionally-invalid-gui-recovery-fixture";
        File.WriteAllText(journalPath, fixture);
        if (RefreshJournal() != 0 || !RequiresAttention || CanRecover || !Summary.Contains("文件已保留")
            || File.ReadAllText(journalPath) != fixture)
            throw new InvalidOperationException("Corrupt recovery data did not remain visible, disabled and preserved.");
    }

    internal Task RunFixtureRecovery() => RecoverAsync();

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
            || expectedIds is not null && !expectedIds.SetEquals(report.Results.Select(item => item.EntryId)))
            throw new JsonException("恢复结果不完整或记录批次已改变，未更改画布状态。");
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
