using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Reports;

namespace NRules.Benchmark.Infrastructure;

/// <summary>
/// Lays out the run folder: <c>run.json</c> with the run metadata,
/// and one BenchmarkDotNet full JSON report per benchmark class.
/// </summary>
public class RunResultWriter(string runDirectory)
{
    private const string ReportSuffix = "-report-full.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <returns><c>true</c> if benchmarks ran and all of them produced results.</returns>
    public bool Write(RunInfo runInfo, IReadOnlyCollection<Summary> summaries)
    {
        if (summaries.Count == 0)
        {
            // Nothing ran (for example --list or --help): do not leave an empty run behind.
            return true;
        }

        Directory.CreateDirectory(runDirectory);
        runInfo.DurationSeconds = Math.Round(summaries.Sum(x => x.TotalTime.TotalSeconds), 1);
        runInfo.Results = MoveReports(summaries);

        var metadataPath = Path.Combine(runDirectory, "run.json");
        File.WriteAllText(metadataPath, JsonSerializer.Serialize(runInfo, JsonOptions));

        Console.WriteLine();
        Console.WriteLine($"Run results: {runDirectory}");

        return runInfo.Results.Count > 0 && runInfo.Results.All(x => x.FailedCases == 0);
    }

    private List<RunResultFile> MoveReports(IReadOnlyCollection<Summary> summaries)
    {
        // BenchmarkDotNet names a report after the benchmark class; a joined run has one report for all classes.
        var summaryByType = new Dictionary<string, Summary>();
        foreach (var summary in summaries)
        {
            var types = summary.BenchmarksCases.Select(x => x.Descriptor.Type.FullName).Distinct().ToList();
            if (types.Count == 1 && types[0] != null) summaryByType[types[0]!] = summary;
        }

        var results = new List<RunResultFile>();
        foreach (var reportDirectory in summaries.Select(x => x.ResultsDirectoryPath).Distinct())
        {
            if (!Directory.Exists(reportDirectory)) continue;

            foreach (var reportPath in Directory.GetFiles(reportDirectory, "*" + ReportSuffix))
            {
                var reportName = Path.GetFileName(reportPath);
                var benchmark = reportName.Substring(0, reportName.Length - ReportSuffix.Length);
                var fileName = benchmark + ".json";
                File.Move(reportPath, Path.Combine(runDirectory, fileName), overwrite: true);

                var reports = summaryByType.TryGetValue(benchmark, out var summary)
                    ? summary.Reports.ToArray()
                    : summaries.SelectMany(x => x.Reports).ToArray();
                results.Add(new RunResultFile
                {
                    Benchmark = benchmark,
                    File = fileName,
                    Cases = reports.Length,
                    FailedCases = reports.Count(x => !x.Success),
                });
            }

            if (!Directory.EnumerateFileSystemEntries(reportDirectory).Any())
            {
                Directory.Delete(reportDirectory);
            }
        }
        return results.OrderBy(x => x.Benchmark, StringComparer.Ordinal).ToList();
    }
}
