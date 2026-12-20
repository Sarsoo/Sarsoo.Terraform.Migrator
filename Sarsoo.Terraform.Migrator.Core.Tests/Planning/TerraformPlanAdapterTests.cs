using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Planning;
using Sarsoo.Terraform.Migrator.Core.Terraform;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Planning;

public sealed class TerraformPlanAdapterTests
{
    [Fact]
    public void DeserializeAndSnapshot_ReadsRecordedChainedProposalPlan()
    {
        var plan = TerraformPlanAdapter.Deserialize(
            ReadFixture("plan-chain-proposal.json"));

        var snapshot = TerraformPlanAdapter.ToSnapshot(plan);

        var candidates = snapshot.ExtractMoveCandidates();
        Assert.Equal(
            ["terraform_data.b"],
            candidates.Deletes.Select(address => address.ToCanonicalString()));
        Assert.Equal(
            ["terraform_data.c"],
            candidates.Creates.Select(address => address.ToCanonicalString()));

        var continuedDelete = Assert.Single(
            snapshot.Changes,
            change => change.Address == "terraform_data.b");
        Assert.Equal(["delete"], continuedDelete.Actions);
        Assert.Equal("terraform_data.a", continuedDelete.PreviousAddress);

        var session = new ProposalSession(snapshot);
        var proposal = Assert.Single(session.CurrentProposals);
        Assert.Equal("terraform_data.b", proposal.From.ToCanonicalString());
        Assert.Equal("terraform_data.c", proposal.To.ToCanonicalString());
        Assert.Equal(MoveEvidenceKind.ResourceRenamed, proposal.Evidence.Kind);
    }

    [Fact]
    public void DeserializeAndSnapshot_ReadsRecordedVerifiedChainPlan()
    {
        var plan = TerraformPlanAdapter.Deserialize(
            ReadFixture("plan-chain-verified.json"));

        var snapshot = TerraformPlanAdapter.ToSnapshot(plan);

        var change = Assert.Single(snapshot.Changes);
        Assert.Equal("terraform_data.c", change.Address);
        Assert.Equal(["no-op"], change.Actions);
        Assert.Equal("terraform_data.a", change.PreviousAddress);
        Assert.Empty(snapshot.ExtractMoveCandidates().Deletes);
        Assert.Empty(snapshot.ExtractMoveCandidates().Creates);
    }

    [Fact]
    public void ToSnapshot_MapsAllTerraformActionSpellings()
    {
        const string json = """
            {
              "format_version": "1.2",
              "complete": true,
              "applyable": true,
              "errored": false,
              "resource_changes": [
                { "address": "aws_instance.noop", "change": { "actions": ["no-op"] } },
                { "address": "aws_instance.create", "change": { "actions": ["create"] } },
                { "address": "aws_instance.update", "change": { "actions": ["update"] } },
                { "address": "aws_instance.replace", "change": { "actions": ["delete", "create"] } },
                { "address": "aws_instance.delete", "change": { "actions": ["delete"] } },
                { "address": "aws_instance.read", "change": { "actions": ["read"] } }
              ]
            }
            """;

        var snapshot = TerraformPlanAdapter.ToSnapshot(
            TerraformPlanAdapter.Deserialize(json));

        Assert.Equal(
            [
                "no-op",
                "create",
                "update",
                "delete,create",
                "delete",
                "read",
            ],
            snapshot.Changes.Select(change => string.Join(",", change.Actions)));
    }

    [Fact]
    public void ToSnapshot_AcceptsDataSourceResourceChanges()
    {
        const string json = """
            {
              "format_version": "1.2",
              "complete": true,
              "applyable": true,
              "errored": false,
              "resource_changes": [
                {
                  "address": "data.aws_ami.ubuntu",
                  "mode": "data",
                  "type": "aws_ami",
                  "name": "ubuntu",
                  "change": { "actions": ["read"] }
                }
              ]
            }
            """;

        var snapshot = TerraformPlanAdapter.ToSnapshot(
            TerraformPlanAdapter.Deserialize(json));

        var change = Assert.Single(snapshot.Changes);
        Assert.Equal("data.aws_ami.ubuntu", change.Address);
        Assert.Equal(["read"], change.Actions);
    }

    [Fact]
    public void ToSnapshot_RejectsErroredPlan()
    {
        const string json = """
            {
              "format_version": "1.2",
              "complete": false,
              "applyable": false,
              "errored": true,
              "resource_changes": []
            }
            """;
        var plan = TerraformPlanAdapter.Deserialize(json);

        Assert.Throws<InvalidOperationException>(
            () => TerraformPlanAdapter.ToSnapshot(plan));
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
