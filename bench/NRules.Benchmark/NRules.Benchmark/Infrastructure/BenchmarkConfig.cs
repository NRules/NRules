using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Perfolizer.Horology;

namespace NRules.Benchmark.Infrastructure;

/// <summary>
/// The one place that defines how benchmarks run and what they export.
/// Benchmark classes must not carry job, diagnoser or exporter attributes.
/// </summary>
public static class BenchmarkConfig
{
    public static IConfig Create(BenchmarkProfile profile, string artifactsPath)
    {
        var config = ManualConfig.CreateEmpty()
            .AddJob(CreateJob(profile))
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddColumnProvider(DefaultColumnProviders.Instance)
            .AddLogger(ConsoleLogger.Default)
            .AddExporter(JsonExporter.Full)
            .WithArtifactsPath(artifactsPath);

        foreach (var analyser in DefaultConfig.Instance.GetAnalysers())
            config.AddAnalyser(analyser);
        foreach (var validator in DefaultConfig.Instance.GetValidators())
            config.AddValidator(validator);

        return config;
    }

    private static Job CreateJob(BenchmarkProfile profile)
    {
        switch (profile)
        {
            case BenchmarkProfile.Full:
                return Job.Default.WithId("Full");
            default:
                return Job.Default
                    .WithToolchain(InProcessEmitToolchain.Instance)
                    .WithLaunchCount(1)
                    .WithWarmupCount(3)
                    .WithIterationCount(12)
                    .WithIterationTime(TimeInterval.FromMilliseconds(100))
                    .WithId("Quick");
        }
    }
}
