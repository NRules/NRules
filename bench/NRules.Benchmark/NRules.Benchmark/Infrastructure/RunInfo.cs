using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BenchmarkDotNet.Environments;
using BenchmarkDotNet.Running;

namespace NRules.Benchmark.Infrastructure;

/// <summary>
/// Metadata of one benchmark run. Written to <c>run.json</c> in the run folder.
/// </summary>
public class RunInfo
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string RunId { get; set; } = string.Empty;
    public string TimestampUtc { get; set; } = string.Empty;
    public string? Label { get; set; }
    public string Profile { get; set; } = string.Empty;
    public string[] Arguments { get; set; } = [];

    public string? Version { get; set; }
    public string? Branch { get; set; }

    /// <summary>
    /// Commit the measured NRules assembly was built from. Falls back to the checkout commit
    /// when the assembly carries no source revision.
    /// </summary>
    public string? Commit { get; set; }
    public string? CommitShort { get; set; }
    public string? CommitTimestamp { get; set; }

    /// <summary>Commit the NRules assembly was built from, or <c>null</c> when unknown.</summary>
    public string? EngineBuildCommit { get; set; }

    /// <summary>Commit the benchmark assembly was built from, or <c>null</c> when unknown.</summary>
    public string? RunnerBuildCommit { get; set; }

    /// <summary>Commit checked out in the working tree when the run started.</summary>
    public string? CheckoutCommit { get; set; }

    /// <summary>State of the working tree when the run started, untracked files included.</summary>
    public bool? IsDirty { get; set; }

    /// <summary>Reasons the commit of this run may not identify the measured code.</summary>
    public List<string> Warnings { get; set; } = new();

    public string? BenchmarkDotNetVersion { get; set; }
    public string Runtime { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public string? Cpu { get; set; }
    public int? PhysicalCoreCount { get; set; }
    public int LogicalCoreCount { get; set; }
    public double MemoryGb { get; set; }

    public double? DurationSeconds { get; set; }
    public List<RunResultFile> Results { get; set; } = new();

    public static RunInfo Capture(RunOptions options)
    {
        var timestamp = DateTime.UtcNow;
        var git = GitInfo.Capture(AppContext.BaseDirectory);

        var engineCommit = GetBuildCommit(typeof(ISession).Assembly);
        var runnerCommit = GetBuildCommit(typeof(RunInfo).Assembly);
        var commit = engineCommit ?? git.Commit;
        var commitShort = commit?.Substring(0, Math.Min(8, commit.Length));
        var commitTimestamp = commit == null || commit == git.Commit
            ? git.CommitTimestamp
            : GitInfo.GetCommitTimestamp(AppContext.BaseDirectory, commit);

        var warnings = new List<string>();
        if (engineCommit == null)
            warnings.Add("The NRules assembly has no build commit; the checkout commit is recorded instead.");
        if (runnerCommit == null)
            warnings.Add("The benchmark assembly has no build commit.");
        if (engineCommit != null && runnerCommit != null && engineCommit != runnerCommit)
            warnings.Add($"Mixed build: NRules was built from {Short(engineCommit)}, the benchmarks from {Short(runnerCommit)}.");
        if (git.Commit != null)
        {
            if (engineCommit != null && engineCommit != git.Commit)
                warnings.Add($"Stale build: NRules was built from {Short(engineCommit)}, the checkout is at {Short(git.Commit)}. Rebuild before the run.");
            if (runnerCommit != null && runnerCommit != git.Commit && runnerCommit != engineCommit)
                warnings.Add($"Stale build: the benchmarks were built from {Short(runnerCommit)}, the checkout is at {Short(git.Commit)}. Rebuild before the run.");
        }

        var runId = timestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        runId += "_" + (commitShort ?? "nogit");
        if (git.IsDirty == true) runId += "-dirty";

        var host = HostEnvironmentInfo.GetCurrent();
        var cpu = host.Cpu.Value;

        return new RunInfo
        {
            RunId = runId,
            TimestampUtc = timestamp.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Label = options.Label,
            Profile = options.Profile.ToString().ToLowerInvariant(),
            Arguments = options.OriginalArgs,
            Version = GetVersion(typeof(ISession).Assembly),
            Branch = git.Branch,
            Commit = commit,
            CommitShort = commitShort,
            CommitTimestamp = commitTimestamp,
            EngineBuildCommit = engineCommit,
            RunnerBuildCommit = runnerCommit,
            CheckoutCommit = git.Commit,
            IsDirty = git.IsDirty,
            Warnings = warnings,
            BenchmarkDotNetVersion = GetVersion(typeof(BenchmarkSwitcher).Assembly),
            Runtime = RuntimeInformation.FrameworkDescription,
            OperatingSystem = RuntimeInformation.OSDescription,
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            Cpu = cpu?.ProcessorName,
            PhysicalCoreCount = cpu?.PhysicalCoreCount,
            LogicalCoreCount = cpu?.LogicalCoreCount ?? Environment.ProcessorCount,
            MemoryGb = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024.0 * 1024.0), 1),
        };
    }

    private static string? GetVersion(Assembly assembly)
    {
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (informationalVersion == null)
            return assembly.GetName().Version?.ToString();

        // The build appends "+<commit hash>" to the version; the commit is recorded separately.
        int metadataIndex = informationalVersion.IndexOf('+');
        return metadataIndex < 0 ? informationalVersion : informationalVersion.Substring(0, metadataIndex);
    }

    /// <summary>
    /// Commit the assembly was built from, taken from the "+&lt;commit hash&gt;" suffix of its
    /// informational version. Returns <c>null</c> unless the suffix is a full commit hash.
    /// </summary>
    private static string? GetBuildCommit(Assembly assembly)
    {
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (informationalVersion == null) return null;

        int metadataIndex = informationalVersion.IndexOf('+');
        if (metadataIndex < 0) return null;

        var revision = informationalVersion.Substring(metadataIndex + 1).ToLowerInvariant();
        return Regex.IsMatch(revision, "^[0-9a-f]{40}$") ? revision : null;
    }

    private static string Short(string commit) => commit.Substring(0, 8);
}

/// <summary>
/// One result file of a run: the BenchmarkDotNet full JSON report of one benchmark class.
/// </summary>
public class RunResultFile
{
    public string Benchmark { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public int Cases { get; set; }
    public int FailedCases { get; set; }
}
