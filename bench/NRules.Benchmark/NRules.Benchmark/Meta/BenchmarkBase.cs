using System;
using System.Globalization;
using NRules.Fluent;

namespace NRules.Benchmark.Meta;

/// <summary>
/// Base class of the rule-level benchmarks.
/// Job settings, diagnosers and exporters come from <see cref="Infrastructure.BenchmarkConfig"/>.
/// </summary>
public abstract class BenchmarkBase
{
    /// <summary>
    /// Default fact counts of two-fact benchmarks, as "fact1Count x fact2Count".
    /// </summary>
    protected static readonly string[] DefaultSizes = ["10x10", "100x100", "1000x1000", "1000x10"];

    protected ISessionFactory Factory { get; set; } = null!;

    protected void SetupRule<T>()
    {
        SetupRules(typeof(T));
    }

    protected void SetupRules(params Type[] ruleTypes)
    {
        var repository = new RuleRepository();
        repository.Load(x => x.NestedTypes().PrivateTypes().From(xx => xx.Type(ruleTypes)));

        Factory = repository.Compile();
    }

    protected static (int Fact1Count, int Fact2Count) ParseSize(string size)
    {
        var parts = size.Split('x');
        if (parts.Length != 2)
            throw new ArgumentException($"Size must have the form <count1>x<count2>. Size={size}");
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
