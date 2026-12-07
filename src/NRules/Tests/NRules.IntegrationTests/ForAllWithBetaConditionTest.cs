using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NRules.Diagnostics;
using NRules.Fluent.Dsl;
using NRules.IntegrationTests.TestAssets;
using NRules.Testing;
using Xunit;

namespace NRules.IntegrationTests;

public class ForAllWithBetaConditionTest : BaseRulesTestFixture
{
    [Fact]
    public void Fire_FactRejectedByBaseCondition_BetaConditionNotEvaluatedFires()
    {
        //Arrange
        var parent = new ParentFact { ToyName = "Ball" };
        var child1 = new ChildFact { Toy = null, IsGood = true };
        var child2 = new ChildFact { Toy = new ToyFact { Name = "Ball" }, IsGood = true };

        Session.Insert(parent);
        Session.Insert(child1);
        Session.Insert(child2);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule().Fired());
    }

    [Fact]
    public void Fire_FactAcceptedByBaseConditionFailsBetaCondition_DoesNotFire()
    {
        //Arrange
        var parent = new ParentFact { ToyName = "Ball" };
        var child1 = new ChildFact { Toy = null, IsGood = true };
        var child2 = new ChildFact { Toy = new ToyFact { Name = "Car" }, IsGood = true };

        Session.Insert(parent);
        Session.Insert(child1);
        Session.Insert(child2);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule().Fired(Times.Never));
    }

    [Fact]
    public void Schema_SingleFactConditionBeforeBetaCondition_EvaluatedInAlphaNetwork()
    {
        //Arrange
        var schema = Session.GetSchema();

        //Act
        var selectionNodes = schema.Nodes
            .Where(x => x.NodeType == NodeType.Selection &&
                        x.Expressions.Any(e => e.Value.Body.ToString().Contains("IsGood")))
            .ToArray();

        //Assert
        Assert.Single(selectionNodes);
    }

    protected override void SetUpRules(IRulesTestSetup setup)
    {
        setup.Rule<TestRule>();
    }

    public class ParentFact
    {
        [NotNull]
        public string? ToyName { get; set; }
    }

    public class ChildFact
    {
        public ToyFact? Toy { get; set; }
        public bool IsGood { get; set; }
    }

    public class ToyFact
    {
        [NotNull]
        public string? Name { get; set; }
    }

    public class TestRule : Rule
    {
        public override void Define()
        {
            ParentFact parent = null!;

            When()
                .Match(() => parent)
                .All<ChildFact>(c => c.Toy != null,
                    c => c.IsGood,
                    c => c.Toy!.Name == parent.ToyName);

            Then()
                .Do(ctx => ctx.NoOp());
        }
    }
}
