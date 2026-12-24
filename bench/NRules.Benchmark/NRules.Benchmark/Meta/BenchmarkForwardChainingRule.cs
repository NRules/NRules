using BenchmarkDotNet.Attributes;
using NRules.Fluent.Dsl;

namespace NRules.Benchmark.Meta;

/// <summary>
/// Forward chaining: the first rule inserts one fact per activation while rules fire,
/// and the second rule joins the inserted fact back to the fact that caused it.
/// Facts enter the network one at a time.
/// </summary>
[BenchmarkCategory("Meta")]
public class BenchmarkForwardChainingRule : BenchmarkBase
{
    private TestFact1[] _facts1 = null!;

    [GlobalSetup]
    public void Setup()
    {
        SetupRules(typeof(ProducerRule), typeof(ConsumerRule));

        _facts1 = new TestFact1[FactCount];
        for (int i = 0; i < FactCount; i++)
        {
            _facts1[i] = new TestFact1{Key = i};
        }
    }

    [Params(10, 100, 1000)]
    public int FactCount { get; set; }

    [Benchmark]
    public int InsertFire()
    {
        var session = Factory.CreateSession();
        session.InsertAll(_facts1);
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

    private class ProducerRule : Rule
    {
        public override void Define()
        {
            TestFact1 fact1 = null!;

            When()
                .Match(() => fact1);

            Then()
                .Do(ctx => ctx.Insert(new TestFact2{Key = fact1.Key}));
        }
    }

    private class ConsumerRule : Rule
    {
        public override void Define()
        {
            TestFact1 fact1 = null!;
            TestFact2 fact2 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact2, x => x.Key == fact1.Key);

            Then()
                .Do(_ => Nothing());
        }

        private void Nothing()
        {
        }
    }
}
