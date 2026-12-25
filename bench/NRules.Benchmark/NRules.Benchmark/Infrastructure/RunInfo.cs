using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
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
    public string? Commit { get; set; }
    public string? CommitShort { get; set; }
    public string? CommitTimestamp { get; set; }
    public bool? IsDirty { get; set; }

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

        var runId = timestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        runId += "_" + (git.CommitShort ?? "nogit");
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
            Commit = git.Commit,
            CommitShort = git.CommitShort,
            CommitTimestamp = git.CommitTimestamp,
            IsDirty = git.IsDirty,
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
