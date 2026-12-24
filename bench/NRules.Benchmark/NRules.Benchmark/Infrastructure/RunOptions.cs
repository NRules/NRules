using System;
using System.Collections.Generic;
using System.IO;

namespace NRules.Benchmark.Infrastructure;

public enum BenchmarkProfile
{
    /// <summary>
    /// Short, in-process run. Low precision, for day-to-day comparisons.
    /// </summary>
    Quick,

    /// <summary>
    /// BenchmarkDotNet default job, out of process. High precision, slow.
    /// </summary>
    Full,
}

/// <summary>
/// Command line options of the benchmark runner.
/// Options that the runner owns are removed; all other arguments go to BenchmarkDotNet.
/// </summary>
public class RunOptions
{
    private const string ProfileOption = "--profile";
    private const string LabelOption = "--label";
    private const string ResultsOption = "--results";
    private const string ArtifactsOption = "--artifacts";

    public BenchmarkProfile Profile { get; private set; } = BenchmarkProfile.Quick;
    public string? Label { get; private set; }
    public string ResultsRoot { get; private set; } = DefaultResultsRoot();

    /// <summary>
    /// Explicit BenchmarkDotNet artifacts path. When set, results go there and no run folder is created.
    /// </summary>
    public string? ArtifactsPath { get; private set; }

    public string[] BenchmarkArgs { get; private set; } = [];
    public string[] OriginalArgs { get; private set; } = [];

    public static RunOptions Parse(string[] args)
    {
        var options = new RunOptions { OriginalArgs = args };
        var benchmarkArgs = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            if (TryReadValue(args, ref i, ProfileOption, out var profile))
            {
                if (!Enum.TryParse<BenchmarkProfile>(profile, ignoreCase: true, out var parsedProfile))
                    throw new ArgumentException($"Unrecognized profile. Profile={profile}, Expected=quick|full");
                options.Profile = parsedProfile;
            }
            else if (TryReadValue(args, ref i, LabelOption, out var label))
            {
                options.Label = label;
            }
            else if (TryReadValue(args, ref i, ResultsOption, out var results))
            {
                options.ResultsRoot = Path.GetFullPath(results);
            }
            else
            {
                int start = i;
                if (TryReadValue(args, ref i, ArtifactsOption, out var artifacts))
                {
                    options.ArtifactsPath = Path.GetFullPath(artifacts);
                }
                for (int j = start; j <= i; j++)
                {
                    benchmarkArgs.Add(args[j]);
                }
            }
        }

        options.BenchmarkArgs = benchmarkArgs.ToArray();
        return options;
    }

    private static bool TryReadValue(string[] args, ref int index, string name, out string value)
    {
        value = string.Empty;
        var arg = args[index];
        if (arg.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
        {
            value = arg.Substring(name.Length + 1);
            return true;
        }
        if (arg.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Option requires a value. Option={name}");
            value = args[++index];
            return true;
        }
        return false;
    }

    private static string DefaultResultsRoot()
    {
        var repositoryRoot = GitInfo.FindRepositoryRoot(AppContext.BaseDirectory);
        var baseDirectory = repositoryRoot != null
            ? Path.Combine(repositoryRoot, "bench")
            : Directory.GetCurrentDirectory();
        return Path.Combine(baseDirectory, "results");
    }
}
