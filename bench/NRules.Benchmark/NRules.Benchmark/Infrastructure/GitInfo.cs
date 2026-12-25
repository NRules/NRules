using System;
using System.Diagnostics;
using System.IO;

namespace NRules.Benchmark.Infrastructure;

/// <summary>
/// State of the git repository the benchmarks were built from.
/// </summary>
public class GitInfo
{
    public string? Branch { get; private set; }
    public string? Commit { get; private set; }
    public string? CommitShort { get; private set; }
    public string? CommitTimestamp { get; private set; }
    public bool? IsDirty { get; private set; }

    public static GitInfo Capture(string startDirectory)
    {
        var info = new GitInfo();
        var root = FindRepositoryRoot(startDirectory);
        if (root == null) return info;

        info.Branch = Run(root, "rev-parse --abbrev-ref HEAD");
        info.Commit = Run(root, "rev-parse HEAD");
        info.CommitShort = Run(root, "rev-parse --short=8 HEAD");
        info.CommitTimestamp = Run(root, "show -s --format=%cI HEAD");
        var status = Run(root, "status --porcelain --untracked-files=normal");
        info.IsDirty = status == null ? null : status.Length > 0;
        return info;
    }

    /// <summary>
    /// Commit timestamp of the given commit, or <c>null</c> when it cannot be read.
    /// </summary>
    public static string? GetCommitTimestamp(string startDirectory, string commit)
    {
        var root = FindRepositoryRoot(startDirectory);
        return root == null ? null : Run(root, $"show -s --format=%cI {commit}");
    }

    public static string? FindRepositoryRoot(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        while (directory != null)
        {
            var gitPath = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(gitPath) || File.Exists(gitPath))
                return directory.FullName;
            directory = directory.Parent;
        }
        return null;
    }

    private static string? Run(string workingDirectory, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(startInfo);
            if (process == null) return null;

            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
