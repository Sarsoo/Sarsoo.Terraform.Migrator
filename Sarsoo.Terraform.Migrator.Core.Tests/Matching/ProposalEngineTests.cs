using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Matching;

public sealed class ProposalEngineTests
{
    [Fact]
    public void Propose_ResourceRenamedInSameModule()
    {
        AssertEvidence(
            "module.app.aws_instance.old",
            "module.app.aws_instance.new",
            MoveEvidenceKind.ResourceRenamed);
    }

    [Fact]
    public void Propose_ModuleCallRenamed()
    {
        AssertEvidence(
            "module.old.aws_instance.web[\"blue\"]",
            "module.new.aws_instance.web[\"blue\"]",
            MoveEvidenceKind.ModuleRenamed);
    }

    [Fact]
    public void Propose_ModuleInsertedAroundResource()
    {
        AssertEvidence(
            "aws_instance.web",
            "module.app.aws_instance.web",
            MoveEvidenceKind.ModuleRelocated);
    }

    [Fact]
    public void Propose_ModuleMovedAndInstanceKeyChanged()
    {
        AssertEvidence(
            "module.old[\"a\"].aws_instance.web",
            "module.new[\"b\"].aws_instance.web",
            MoveEvidenceKind.ModuleRelocated);
    }

    [Fact]
    public void Propose_ResourceAndModulePathChanged()
    {
        AssertEvidence(
            "module.old.aws_instance.old",
            "module.new.aws_instance.new",
            MoveEvidenceKind.RenamedAndRelocated);
    }

    [Fact]
    public void Propose_InstanceKeyChangedBetweenCountAndForEach()
    {
        AssertEvidence(
            "aws_instance.web[0]",
            "aws_instance.web[\"small\"]",
            MoveEvidenceKind.InstanceKeyChanged);
    }

    [Fact]
    public void Propose_ResourceTypeChangedRequiresProviderConfirmation()
    {
        var proposal = AssertEvidence(
            "aws_instance.web",
            "aws_spot_instance_request.web",
            MoveEvidenceKind.ResourceTypeChanged);

        Assert.True(proposal.Evidence.RequiresProviderConfirmation);
    }

    [Theory]
    [InlineData("aws_instance.web", "data.aws_instance.web")]
    [InlineData("data.aws_ami.old", "data.aws_ami.new[0]")]
    [InlineData("aws_instance.old[0]", "aws_instance.new[\"a\"]")]
    [InlineData("aws_instance.old", "aws_instance.old")]
    public void Propose_DoesNotSuggestIncompatibleOrUnsupportedPair(string from, string to)
    {
        Assert.Null(ProposalEngine.Classify(Parse(from), Parse(to)));
    }

    [Fact]
    public void Propose_ReturnsAllCandidatesWithoutSelectingOne()
    {
        var proposals = ProposalEngine.Propose(
            [Parse("aws_instance.a"), Parse("aws_instance.b")],
            [Parse("aws_instance.c")]);

        Assert.Equal(2, proposals.Count);
        Assert.All(proposals, proposal =>
        {
            Assert.Equal(MoveEvidenceKind.ResourceRenamed, proposal.Evidence.Kind);
            Assert.Equal("aws_instance.c", proposal.To.ToCanonicalString());
        });
        Assert.Equal(
            ["aws_instance.a", "aws_instance.b"],
            proposals.Select(proposal => proposal.From.ToCanonicalString()));
    }

    [Fact]
    public void Propose_OrdersByEvidenceThenAddress()
    {
        var proposals = ProposalEngine.Propose(
            [Parse("aws_instance.old")],
            [
                Parse("aws_instance.new"),
                Parse("aws_instance.old[0]"),
                Parse("module.app.aws_instance.old"),
                Parse("module.old.aws_instance.old"),
            ]);

        Assert.Equal(
            [
                MoveEvidenceKind.ResourceRenamed,
                MoveEvidenceKind.ModuleRelocated,
                MoveEvidenceKind.ModuleRelocated,
                MoveEvidenceKind.InstanceKeyChanged,
            ],
            proposals.Select(proposal => proposal.Evidence.Kind));
    }

    private static MoveProposal AssertEvidence(
        string from,
        string to,
        MoveEvidenceKind expected)
    {
        var proposal = Assert.Single(ProposalEngine.Propose([Parse(from)], [Parse(to)]));
        Assert.Equal(expected, proposal.Evidence.Kind);
        Assert.False(string.IsNullOrWhiteSpace(proposal.Evidence.Description));
        return proposal;
    }

    private static TerraformAddress Parse(string text)
    {
        return TerraformAddressParser.Parse(text);
    }
}
