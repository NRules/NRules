using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using BenchmarkDotNet.Attributes;
using NRules.RuleModel;
using NRules.RuleModel.Builders;

namespace NRules.Benchmark.Meta;

/// <summary>
/// Many fact types, one rule per type. Measures how facts are routed to their type in the alpha network.
/// </summary>
[BenchmarkCategory("Meta")]
public class BenchmarkManyFactTypes : BenchmarkBase
{
    private object[] _facts = null!;

    [GlobalSetup]
    public void Setup()
    {
        var types = new List<Type>();
        var type = typeof(TestFact);
        for (int i = 0; i < TypeCount; i++)
        {
            types.Add(type);
            type = typeof(TestFact<>).MakeGenericType(type);
        }

        var rules = new List<IRuleDefinition>();
        for (int i = 0; i < types.Count; i++)
        {
            rules.Add(BuildRule(i, types[i]));
        }

        var compiler = new RuleCompiler();
        Factory = compiler.Compile(rules);

        _facts = new object[FactCount];
        for (int i = 0; i < FactCount; i++)
        {
            _facts[i] = Activator.CreateInstance(types[i % types.Count])!;
        }
    }

    [Params(10, 100)]
    public int TypeCount { get; set; }

    [Params(1000)]
    public int FactCount { get; set; }

    [Benchmark]
    public int Insert()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts);
        return session.Fire();
    }

    [Benchmark]
    public int InsertIncremental()
    {
        var session = Factory.CreateSession();
        foreach (var fact in _facts)
        {
            session.Insert(fact);
        }
        return session.Fire();
    }

    [Benchmark]
    public int InsertUpdate()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts);
        session.UpdateAll(_facts);
        return session.Fire();
    }

    [Benchmark]
    public int InsertRetract()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts);
        session.RetractAll(_facts);
        return session.Fire();
    }

    public class TestFact
    {
    }

    /// <summary>
    /// Nesting this type in itself gives any number of distinct fact types.
    /// </summary>
    public class TestFact<T>
    {
    }

    private static IRuleDefinition BuildRule(int index, Type factType)
    {
        var builder = new RuleBuilder();
        builder.Name($"TestRule{index}");

        var group = builder.LeftHandSide();
        group.Pattern(factType, "fact");

        var actions = builder.RightHandSide();
        Expression<Action<IContext>> action = ctx => Nothing();
        actions.Action(action);

        return builder.Build();
    }

    private static void Nothing()
    {
    }
}
