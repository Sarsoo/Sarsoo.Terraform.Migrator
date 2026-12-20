using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Output;
using Sarsoo.Terraform.Migrator.Core.Planning;
using Sarsoo.Terraform.Migrator.Core.Terraform;
using Sarsoo.Terraform.Migrator.Core.Validation;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Validation;

public sealed class MoveVerifierTests
{
    [Fact]
    public void Verify_AcceptsChainedMoveResolvedToEarlierOrigin()
    {
        var plan = TerraformPlanAdapter.ToSnapshot(
            TerraformPlanAdapter.Deserialize(
                ReadFixture("plan-chain-verified.json")));
        var nextMove = Move("terraform_data.b", "terraform_data.c");
        var history = new[]
        {
            History("terraform_data.a", "terraform_data.b"),
            History("terraform_data.b", "terraform_data.c"),
        };

        var result = Assert.Single(
            MoveVerifier.Verify(plan, [nextMove], history));

        Assert.True(result.Verified);
        Assert.Equal("terraform_data.a", result.PreviousAddress);
        Assert.Equal("previous_address = terraform_data.a", result.Message);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("delete", "create")]
    public void Verify_AllowsConfigurationUpdateOrReplacementAfterMove(
        params string[] actions)
    {
        var plan = new PlanSnapshot(
        [
            new PlanResourceChange(
                "terraform_data.c",
                actions,
                previousAddress: "terraform_data.a"),
        ]);
        var move = Move("terraform_data.b", "terraform_data.c");
        var history = new[]
        {
            History("terraform_data.a", "terraform_data.b"),
            History("terraform_data.b", "terraform_data.c"),
        };

        var result = Assert.Single(
            MoveVerifier.Verify(plan, [move], history));

        Assert.True(result.Verified);
    }

    [Fact]
    public void Verify_ReportsMissingDestination()
    {
        var plan = new PlanSnapshot(
        [
            new PlanResourceChange("aws_instance.other", ["no-op"]),
        ]);
        var move = Move("aws_instance.old", "aws_instance.new");

        var result = Assert.Single(
            MoveVerifier.Verify(plan, [move], [History(move.From, move.To)]));

        Assert.False(result.Verified);
        Assert.Contains("does not contain resource address 'aws_instance.new'", result.Message);
    }

    [Fact]
    public void Verify_ReportsMissingPreviousAddress()
    {
        var plan = new PlanSnapshot(
        [
            new PlanResourceChange("aws_instance.new", ["create"]),
        ]);
        var move = Move("aws_instance.old", "aws_instance.new");

        var result = Assert.Single(
            MoveVerifier.Verify(plan, [move], [History(move.From, move.To)]));

        Assert.False(result.Verified);
        Assert.Null(result.PreviousAddress);
        Assert.Contains("without a previous_address", result.Message);
    }

    [Fact]
    public void Verify_ReportsUnexpectedPreviousAddress()
    {
        var plan = new PlanSnapshot(
        [
            new PlanResourceChange(
                "aws_instance.new",
                ["no-op"],
                previousAddress: "aws_instance.unrelated"),
        ]);
        var move = Move("aws_instance.old", "aws_instance.new");

        var result = Assert.Single(
            MoveVerifier.Verify(plan, [move], [History(move.From, move.To)]));

        Assert.False(result.Verified);
        Assert.Equal("aws_instance.unrelated", result.PreviousAddress);
        Assert.Contains("expected one of: aws_instance.old", result.Message);
    }

    private static ConfirmedMove Move(string from, string to)
    {
        return new ConfirmedMove(
            Parse(from),
            Parse(to),
            Evidence: null,
            RequiresProviderConfirmation: false);
    }

    private static ExistingMovedBlock History(string from, string to)
    {
        return new ExistingMovedBlock(Parse(from), Parse(to));
    }

    private static ExistingMovedBlock History(
        TerraformAddress from,
        TerraformAddress to)
    {
        return new ExistingMovedBlock(from, to);
    }

    private static TerraformAddress Parse(string text)
    {
        return TerraformAddressParser.Parse(text);
    }

    private static string ReadFixture(string name)
    {
        return File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "Terraform",
            name));
    }
}
