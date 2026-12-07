using System.Diagnostics.CodeAnalysis;
using NRules.Fluent.Dsl;
using NRules.IntegrationTests.TestAssets;
using NRules.Testing;
using Xunit;

namespace NRules.IntegrationTests;

public class QueryAliasInWhereConditionTest : BaseRulesTestFixture
{
    [Fact]
    public void Fire_MatchingFact_Fires()
    {
        //Arrange
        var fact = new FactType { Key = "Valid" };

        Session.Insert(fact);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule().Fired());
    }

    [Fact]
    public void Fire_NonMatchingFact_DoesNotFire()
    {
        //Arrange
        var fact = new FactType { Key = "Invalid" };

        Session.Insert(fact);

        //Act
        Session.Fire();

        //Assert
        Verify(x => x.Rule().Fired(Times.Never));
    }

    protected override void SetUpRules(IRulesTestSetup setup)
    {
        setup.Rule<TestRule>();
    }

    public class FactType
    {
        [NotNull]
        public string? Key { get; set; }
    }

    public class TestRule : Rule
    {
        public override void Define()
        {
            FactType fact = null!;

            When()
                .Query(() => fact, q => q
                    .Match<FactType>()
                    .Where(x => fact.Key == "Valid"));

            Then()
                .Do(ctx => ctx.NoOp());
        }
    }
}
