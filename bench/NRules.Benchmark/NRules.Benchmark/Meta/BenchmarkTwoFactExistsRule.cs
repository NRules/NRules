using System;
using System.Collections.Generic;
using BenchmarkDotNet.Attributes;
using NRules.Fluent.Dsl;

namespace NRules.Benchmark.Meta;

/// <summary>
/// Correlated existential: the condition of the quantified fact refers to an earlier fact.
/// Half of the first facts have matching second facts.
/// </summary>
[BenchmarkCategory("Meta")]
public class BenchmarkTwoFactExistsRule : BenchmarkBase
{
    private TestFact1[] _facts1 = null!;
    private TestFact2[] _facts2 = null!;

    [GlobalSetup]
    public void Setup()
    {
        SetupRule<TestRule>();
        var (fact1Count, fact2Count) = ParseSize(Size);

        _facts1 = new TestFact1[fact1Count];
        for (int i = 0; i < fact1Count; i++)
        {
            _facts1[i] = new TestFact1{Key = i};
        }

        _facts2 = new TestFact2[fact2Count];
        for (int i = 0; i < fact2Count; i++)
        {
            _facts2[i] = new TestFact2{Key = i * 2};
        }
    }

    [ParamsSource(nameof(Sizes))]
    public string Size { get; set; } = null!;

    public static IEnumerable<string> Sizes => DefaultSizes;

    [Benchmark]
    public int Insert()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        return session.Fire();
    }

    [Benchmark]
    public int InsertIncremental()
    {
        var session = Factory.CreateSession();
        int count = Math.Max(_facts1.Length, _facts2.Length);
        for (int i = 0; i < count; i++)
        {
            if (i < _facts1.Length) session.Insert(_facts1[i]);
            if (i < _facts2.Length) session.Insert(_facts2[i]);
        }
        return session.Fire();
    }

    [Benchmark]
    public int InsertUpdate()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        session.UpdateAll(_facts1);
        session.UpdateAll(_facts2);
        return session.Fire();
    }

    [Benchmark]
    public int InsertRetract()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        session.RetractAll(_facts2);
        session.RetractAll(_facts1);
        return session.Fire();
    }

    private class TestFact1
    {
        public int Key { get; set; }
    }

    private class TestFact2
    {
        public int Key { get; set; }
    }

    private class TestRule : Rule
    {
        public override void Define()
        {
            TestFact1 fact1 = null!;

            When()
                .Match(() => fact1)
                .Exists<TestFact2>(x => x.Key == fact1.Key);

            Then()
                .Do(_ => Nothing());
        }

        private void Nothing()
        {
        }
    }
}
