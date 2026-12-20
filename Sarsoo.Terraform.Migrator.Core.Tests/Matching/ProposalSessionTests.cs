using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Planning;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Matching;

public sealed class ProposalSessionTests
{
    [Fact]
    public void Confirm_ReservesBothEndpointsAndRemovesCompetingProposals()
    {
        var oldA = Parse("aws_instance.a");
        var oldB = Parse("aws_instance.b");
        var replacement = Parse("aws_instance.c");
        var session = Session([oldA, oldB], [replacement]);

        Assert.Equal(2, session.CurrentProposals.Count);

        var result = session.Confirm(oldA, replacement);

        Assert.True(result.Success);
        Assert.Equal(MoveEvidenceKind.ResourceRenamed, result.ConfirmedMove?.Evidence?.Kind);
        Assert.Equal([oldB], session.RemainingDeletes);
        Assert.Empty(session.RemainingCreates);
        Assert.Empty(session.CurrentProposals);
        Assert.Single(session.ConfirmedMoves);
    }

    [Fact]
    public void Confirm_RejectsUsedAndUnknownEndpoints()
    {
        var oldA = Parse("aws_instance.a");
        var oldB = Parse("aws_instance.b");
        var created = Parse("aws_instance.c");
        var session = Session([oldA, oldB], [created]);
        Assert.True(session.Confirm(oldA, created).Success);

        Assert.Equal(
            ConfirmationError.AlreadyConfirmed,
            session.Confirm(oldA, created).Error);
        Assert.Equal(
            ConfirmationError.AlreadyConfirmed,
            session.Confirm(oldB, created).Error);
        Assert.Equal(
            ConfirmationError.UnknownDeleteAddress,
            session.Confirm(Parse("aws_instance.missing"), created).Error);
        Assert.Equal(
            ConfirmationError.UnknownCreateAddress,
            session.Confirm(oldB, Parse("aws_instance.missing")).Error);
    }

    [Fact]
    public void Confirm_RejectsCrossModeAndSameAddress()
    {
        var managed = Parse("aws_instance.a");
        var data = Parse("data.aws_instance.b");
        var session = Session([managed], [data]);

        var crossMode = session.Confirm(managed, data);
        Assert.False(crossMode.Success);
        Assert.Equal(ConfirmationError.IncompatibleResourceMode, crossMode.Error);

        var sameSession = new ProposalSession(new MoveCandidateSet([managed], [managed]));
        Assert.Equal(
            ConfirmationError.SameAddress,
            sameSession.Confirm(managed, managed).Error);
    }

    [Fact]
    public void Confirm_AllowsManualPairWithoutStructuralEvidence()
    {
        var oldAddress = Parse("module.a.aws_s3_bucket.logs");
        var newAddress = Parse("module.b.aws_s3_bucket.archive[\"central\"]");
        var session = Session([oldAddress], [newAddress]);

        Assert.Empty(session.CurrentProposals);
        var result = session.Confirm(oldAddress, newAddress);

        Assert.True(result.Success);
        Assert.Null(result.ConfirmedMove?.Evidence);
        Assert.Equal(oldAddress, result.ConfirmedMove?.From);
        Assert.Equal(newAddress, result.ConfirmedMove?.To);
    }

    [Fact]
    public void Confirm_FlagsTypeChangeEvenForManualPair()
    {
        var oldAddress = Parse("module.a.aws_instance.web");
        var typeAddress = Parse("aws_spot_instance_request.web");
        var session = Session([oldAddress], [typeAddress]);

        var result = session.Confirm(oldAddress, typeAddress);

        Assert.True(result.Success);
        Assert.Null(result.ConfirmedMove?.Evidence);
        Assert.True(result.ConfirmedMove?.RequiresProviderConfirmation);
    }

    [Fact]
    public void RejectProposal_HidesOnlyThatPair()
    {
        var oldAddress = Parse("aws_instance.a");
        var first = Parse("aws_instance.b");
        var second = Parse("aws_instance.c");
        var session = Session([oldAddress], [first, second]);

        Assert.True(session.RejectProposal(oldAddress, first));

        var remaining = Assert.Single(session.CurrentProposals);
        Assert.Equal(second, remaining.To);
        Assert.Equal([first, second], session.RemainingCreates);

        Assert.False(session.RejectProposal(Parse("aws_instance.missing"), second));
        Assert.True(session.Confirm(oldAddress, first).Success);
    }

    [Fact]
    public void SkipDelete_RemovesItFromReviewAndCanBeUndone()
    {
        var oldAddress = Parse("aws_instance.a");
        var created = Parse("aws_instance.b");
        var session = Session([oldAddress], [created]);

        Assert.True(session.SkipDelete(oldAddress));
        Assert.Empty(session.RemainingDeletes);
        Assert.Empty(session.CurrentProposals);
        Assert.Equal([oldAddress], session.SkippedDeletes);
        Assert.Equal(
            ConfirmationError.DeleteAddressSkipped,
            session.Confirm(oldAddress, created).Error);

        Assert.True(session.UnskipDelete(oldAddress));
        Assert.Single(session.CurrentProposals);
    }

    [Fact]
    public void SessionFromPlan_UsesOnlyExtractedCandidatePairs()
    {
        var plan = new PlanSnapshot(
        [
            new PlanResourceChange("aws_instance.old", ["delete"]),
            new PlanResourceChange("aws_instance.new", ["create"]),
            new PlanResourceChange("aws_instance.replaced", ["delete", "create"]),
        ]);

        var session = new ProposalSession(plan);

        var proposal = Assert.Single(session.CurrentProposals);
        Assert.Equal("aws_instance.old", proposal.From.ToCanonicalString());
        Assert.Equal("aws_instance.new", proposal.To.ToCanonicalString());
    }

    private static ProposalSession Session(
        TerraformAddress[] deletes,
        TerraformAddress[] creates)
    {
        return new ProposalSession(new MoveCandidateSet(deletes, creates));
    }

    private static TerraformAddress Parse(string text)
    {
        return TerraformAddressParser.Parse(text);
    }
}
