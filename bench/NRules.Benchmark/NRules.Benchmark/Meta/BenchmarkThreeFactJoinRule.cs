using BenchmarkDotNet.Attributes;
using NRules.Fluent.Dsl;

namespace NRules.Benchmark.Meta;

/// <summary>
/// Chain of two joins over three fact types, each on a key.
/// Each fact matches two facts of the next type.
/// </summary>
[BenchmarkCategory("Meta")]
public class BenchmarkThreeFactJoinRule : BenchmarkBase
{
    private TestFact1[] _facts1 = null!;
    private TestFact2[] _facts2 = null!;
    private TestFact3[] _facts3 = null!;

    [GlobalSetup]
    public void Setup()
    {
        SetupRule<TestRule>();

        _facts1 = new TestFact1[FactCount];
        _facts2 = new TestFact2[FactCount];
        _facts3 = new TestFact3[FactCount];
        for (int i = 0; i < FactCount; i++)
        {
            _facts1[i] = new TestFact1{Key = i / 2};
            _facts2[i] = new TestFact2{Key = i / 2};
            _facts3[i] = new TestFact3{Key = i / 2};
        }
    }

    [Params(10, 100, 1000)]
    public int FactCount { get; set; }

    [Benchmark]
    public int Insert()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        session.InsertAll(_facts3);
        return session.Fire();
    }

    [Benchmark]
    public int InsertIncremental()
    {
        var session = Factory.CreateSession();
        for (int i = 0; i < FactCount; i++)
        {
            session.Insert(_facts1[i]);
            session.Insert(_facts2[i]);
            session.Insert(_facts3[i]);
        }
        return session.Fire();
    }

    [Benchmark]
    public int InsertUpdate()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        session.InsertAll(_facts3);
        session.UpdateAll(_facts1);
        session.UpdateAll(_facts2);
        session.UpdateAll(_facts3);
        return session.Fire();
    }

    [Benchmark]
    public int InsertRetract()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
        session.InsertAll(_facts2);
        session.InsertAll(_facts3);
        session.RetractAll(_facts3);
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

    private class TestFact3
    {
        public int Key { get; set; }
    }

    private class TestRule : Rule
    {
        public override void Define()
        {
            TestFact1 fact1 = null!;
            TestFact2 fact2 = null!;
            TestFact3 fact3 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact2, x => x.Key == fact1.Key)
                .Match(() => fact3, x => x.Key == fact2.Key);

            Then()
                .Do(_ => Nothing());
        }

        private void Nothing()
        {
        }
    }
}
