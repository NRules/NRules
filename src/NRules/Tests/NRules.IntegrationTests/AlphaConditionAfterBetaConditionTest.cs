using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NRules.Diagnostics;
using NRules.Fluent.Dsl;
using NRules.IntegrationTests.TestAssets;
using NRules.Testing;
using Xunit;

namespace NRules.IntegrationTests;

public class AlphaConditionAfterBetaConditionTest : BaseRulesTestFixture
{
    [Fact]
    public void Fire_FactFailsBetaGuard_AlphaConditionNotEvaluatedDoesNotFire()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1" };
        var fact2 = new FactType2 { Key = "Key2", Nested = null };

        Session.Insert(fact1);
        Session.Insert(fact2);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<PinnedConditionRule>().Fired(Times.Never));
    }

    [Fact]
    public void Fire_FactPassesBetaGuardAndAlphaCondition_Fires()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1" };
        var fact2 = new FactType2 { Key = "Key1", Nested = new NestedType { Value = "Valid" } };

        Session.Insert(fact1);
        Session.Insert(fact2);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<PinnedConditionRule>().Fired());
    }

    [Fact]
    public void Fire_FactPassesBetaGuardFailsAlphaCondition_DoesNotFire()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1" };
        var fact2 = new FactType2 { Key = "Key1", Nested = new NestedType { Value = "Invalid" } };

        Session.Insert(fact1);
        Session.Insert(fact2);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<PinnedConditionRule>().Fired(Times.Never));
    }

    [Fact]
    public void Schema_AlphaConditionAfterBetaConditionOnSameFact_EvaluatedInJoinNodeInOrder()
    {
        //Arrange
        var schema = Session.GetSchema();

        //Act
        var selectionNodes = schema.Nodes
            .Where(x => x.NodeType == NodeType.Selection && x.OutputType == typeof(FactType2))
            .ToArray();
        var joinNode = schema.Nodes
            .Single(x => x.NodeType == NodeType.Join &&
                         x.Expressions.Any(e => e.Value.Body.ToString().Contains("Nested")));
        var conditions = joinNode.Expressions.Select(x => x.Value.Body.ToString()).ToArray();

        //Assert
        Assert.Empty(selectionNodes);
        Assert.Contains("fact1.Key", conditions[0]);
        Assert.Contains("Nested", conditions[1]);
    }

    [Fact]
    public void Schema_AlphaConditionAfterBetaConditionOnDifferentFact_EvaluatedInAlphaNetwork()
    {
        //Arrange
        var schema = Session.GetSchema();

        //Act
        var selectionNodes = schema.Nodes
            .Where(x => x.NodeType == NodeType.Selection && x.OutputType == typeof(FactType3))
            .ToArray();

        //Assert
        Assert.Single(selectionNodes);
    }

    [Fact]
    public void Fire_ConditionNotUsingPatternFact_ReportsOnlyUsedFactsAsArguments()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1", Allow = true };
        var fact3 = new FactType3 { Value = "Valid" };

        var arguments = new List<object?>();
        Session.Events.LhsExpressionEvaluatedEvent += (_, args) =>
        {
            if (args.Expression.ToString() == "fact1 => fact1.Allow")
                arguments.AddRange(args.Arguments);
        };

        Session.Insert(fact1);
        Session.Insert(fact3);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<HoistedConditionRule>().Fired());
        Assert.Collection(arguments, x => Assert.Same(fact1, x));
    }

    [Fact]
    public void Fire_ConditionNotUsingAnyFact_Fires()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1" };
        var fact4 = new FactType4();

        Session.Insert(fact1);
        Session.Insert(fact4);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<NoFactConditionRule>().Fired());
    }

    [Fact]
    public void Schema_ConditionNotUsingAnyFact_EvaluatedInAlphaNetwork()
    {
        //Arrange
        var schema = Session.GetSchema();

        //Act
        var selectionNodes = schema.Nodes
            .Where(x => x.NodeType == NodeType.Selection && x.OutputType == typeof(FactType4))
            .ToArray();

        //Assert
        Assert.Single(selectionNodes);
    }

    [Fact]
    public void Schema_ConditionNotUsingAnyFactAfterBetaCondition_EvaluatedInAlphaNetwork()
    {
        //Arrange
        var schema = Session.GetSchema();

        //Act
        var selectionNodes = schema.Nodes
            .Where(x => x.NodeType == NodeType.Selection && x.OutputType == typeof(FactType5))
            .ToArray();

        //Assert
        Assert.Single(selectionNodes);
    }

    [Fact]
    public void Fire_ConditionNotUsingAnyFactAfterBetaCondition_Fires()
    {
        //Arrange
        var fact1 = new FactType1 { Key = "Key1" };
        var fact5 = new FactType5 { Key = "Key1" };

        Session.Insert(fact1);
        Session.Insert(fact5);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule<PinnedNoFactConditionRule>().Fired());
    }

    protected override void SetUpRules(IRulesTestSetup setup)
    {
        setup.Rule<PinnedConditionRule>();
        setup.Rule<HoistedConditionRule>();
        setup.Rule<NoFactConditionRule>();
        setup.Rule<PinnedNoFactConditionRule>();
    }

    public class FactType1
    {
        [NotNull]
        public string? Key { get; set; }
        public bool Allow { get; set; }
    }

    public class FactType2
    {
        [NotNull]
        public string? Key { get; set; }
        public NestedType? Nested { get; set; }
    }

    public class FactType3
    {
        [NotNull]
        public string? Value { get; set; }
    }

    public class FactType4
    {
    }

    public class FactType5
    {
        [NotNull]
        public string? Key { get; set; }
    }

    public class NestedType
    {
        [NotNull]
        public string? Value { get; set; }
    }

    public class PinnedConditionRule : Rule
    {
        public override void Define()
        {
            FactType1 fact1 = null!;
            FactType2 fact2 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact2,
                    f => f.Key == fact1.Key,
                    f => f.Nested!.Value == "Valid");

            Then()
                .Do(ctx => ctx.NoOp());
        }
    }

    public class HoistedConditionRule : Rule
    {
        public override void Define()
        {
            FactType1 fact1 = null!;
            FactType3 fact3 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact3,
                    f => fact1.Allow,
                    f => f.Value == "Valid");

            Then()
                .Do(ctx => ctx.NoOp());
        }
    }

    public class NoFactConditionRule : Rule
    {
        public override void Define()
        {
            FactType1 fact1 = null!;
            FactType4 fact4 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact4, f => IsEnabled);

            Then()
                .Do(ctx => ctx.NoOp());
        }

        private static bool IsEnabled => true;
    }

    public class PinnedNoFactConditionRule : Rule
    {
        public override void Define()
        {
            FactType1 fact1 = null!;
            FactType5 fact5 = null!;

            When()
                .Match(() => fact1)
                .Match(() => fact5,
                    f => f.Key == fact1.Key,
                    f => IsEnabled);

            Then()
                .Do(ctx => ctx.NoOp());
        }

        private static bool IsEnabled => true;
    }
}
