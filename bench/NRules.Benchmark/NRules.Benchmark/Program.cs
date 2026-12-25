using System;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Running;
using NRules.Benchmark.Infrastructure;

namespace NRules.Benchmark;

public class Program
{
    static int Main(string[] args)
    {
        var options = RunOptions.Parse(args);
        var runInfo = RunInfo.Capture(options);
        foreach (var warning in runInfo.Warnings)
            Console.Error.WriteLine($"warning: {warning}");
        var runDirectory = options.ArtifactsPath ?? Path.Combine(options.ResultsRoot, runInfo.RunId);

        var config = BenchmarkConfig.Create(options.Profile, runDirectory);
        var summaries = BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(options.BenchmarkArgs, config)
            .ToArray();

        var writer = new RunResultWriter(runDirectory);
        return writer.Write(runInfo, summaries) ? 0 : 1;
    }
}
