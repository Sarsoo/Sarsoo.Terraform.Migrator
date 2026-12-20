using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Planning;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Planning;

public sealed class PlanSnapshotTests
{
    [Fact]
    public void ExtractMoveCandidates_SelectsOnlyPureDeletesAndCreates()
    {
        var snapshot = new PlanSnapshot(
        [
            Change("aws_instance.deleted", "delete"),
            Change("aws_instance.created", "create"),
            Change("aws_instance.unchanged", "no-op"),
            Change("aws_instance.updated", "update"),
            Change("aws_instance.replaced", "delete", "create"),
            Change("aws_instance.create_first", "create", "delete"),
            Change("data.aws_ami.lookup", "read"),
            ChangeWithPrevious("aws_instance.already_moved", "delete", "aws_instance.old"),
            ChangeWithPrevious("aws_instance.already_moved_noop", "no-op", "aws_instance.old"),
            new PlanResourceChange("aws_instance.other", ["update", "delete"]),
        ]);

        var candidates = snapshot.ExtractMoveCandidates();

        Assert.Equal(
            ["aws_instance.deleted", "aws_instance.already_moved"],
            candidates.Deletes.Select(address => address.ToCanonicalString()));
        Assert.Equal(
            ["aws_instance.created"],
            candidates.Creates.Select(address => address.ToCanonicalString()));
        Assert.Empty(candidates.Problems);
    }

    [Fact]
    public void ExtractMoveCandidates_PreservesModuleAndKeyAddresses()
    {
        var snapshot = new PlanSnapshot(
        [
            Change("module.old[0].aws_instance.web[\"blue\"]", "delete"),
            Change("module.new[\"api\"].data.aws_ami.ubuntu", "create"),
        ]);

        var candidates = snapshot.ExtractMoveCandidates();

        Assert.Equal(
            TerraformAddressParser.Parse("module.old[0].aws_instance.web[\"blue\"]"),
            Assert.Single(candidates.Deletes));
        Assert.Equal(
            TerraformAddressParser.Parse("module.new[\"api\"].data.aws_ami.ubuntu"),
            Assert.Single(candidates.Creates));
    }

    [Fact]
    public void ExtractMoveCandidates_AllowsChainedDeleteWithPreviousAddress()
    {
        var snapshot = new PlanSnapshot(
        [
            new PlanResourceChange(
                "terraform_data.b",
                ["delete"],
                previousAddress: "terraform_data.a"),
            new PlanResourceChange("terraform_data.c", ["create"]),
        ]);

        var candidates = snapshot.ExtractMoveCandidates();

        Assert.Equal(
            ["terraform_data.b"],
            candidates.Deletes.Select(address => address.ToCanonicalString()));
        Assert.Equal(
            ["terraform_data.c"],
            candidates.Creates.Select(address => address.ToCanonicalString()));

        var session = new ProposalSession(snapshot);
        var proposal = Assert.Single(session.CurrentProposals);
        Assert.Equal("terraform_data.b", proposal.From.ToCanonicalString());
        Assert.Equal("terraform_data.c", proposal.To.ToCanonicalString());
    }

    [Fact]
    public void ExtractMoveCandidates_RecordsMalformedRelevantAddresses()
    {
        var snapshot = new PlanSnapshot(
        [
            Change("aws_instance.not-valid[", "delete"),
            Change("aws_instance.also_bad[", "update"),
        ]);

        var candidates = snapshot.ExtractMoveCandidates();

        Assert.Empty(candidates.Deletes);
        Assert.Empty(candidates.Creates);
        var problem = Assert.Single(candidates.Problems);
        Assert.Equal(AddressRole.Delete, problem.Role);
        Assert.Equal("aws_instance.not-valid[", problem.Address);
        Assert.Contains("Invalid Terraform address", problem.Message);
    }

    [Fact]
    public void ExtractMoveCandidates_DeduplicatesAddresses()
    {
        var snapshot = new PlanSnapshot(
        [
            Change("aws_instance.deleted", "delete"),
            Change("aws_instance.deleted", "delete"),
        ]);

        var candidates = snapshot.ExtractMoveCandidates();

        Assert.Single(candidates.Deletes);
    }

    private static PlanResourceChange Change(
        string address,
        params string[] actions)
    {
        return new PlanResourceChange(address, actions);
    }

    private static PlanResourceChange ChangeWithPrevious(
        string address,
        string action,
        string previousAddress)
    {
        return new PlanResourceChange(address, [action], previousAddress);
    }
}
