using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Planning;

namespace Sarsoo.Terraform.Migrator.Core.Matching;

/// <summary>
/// Holds the user's decisions for one plan. Confirmed endpoints are reserved,
/// rejected suggestions stay hidden, and every remaining proposal is derived
/// from the addresses that are still unmatched.
/// </summary>
public sealed class ProposalSession
{
    private readonly TerraformAddress[] _deletes;
    private readonly TerraformAddress[] _creates;
    private readonly HashSet<TerraformAddress> _deleteSet;
    private readonly HashSet<TerraformAddress> _createSet;
    private readonly HashSet<TerraformAddress> _confirmedDeletes = [];
    private readonly HashSet<TerraformAddress> _confirmedCreates = [];
    private readonly HashSet<TerraformAddress> _skippedDeletes = [];
    private readonly HashSet<(TerraformAddress From, TerraformAddress To)> _rejected = [];
    private readonly List<ConfirmedMove> _confirmed = [];

    public ProposalSession(MoveCandidateSet candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        _deletes = candidates.Deletes.Distinct().ToArray();
        _creates = candidates.Creates.Distinct().ToArray();
        _deleteSet = _deletes.ToHashSet();
        _createSet = _creates.ToHashSet();
    }

    public ProposalSession(PlanSnapshot plan)
        : this((plan ?? throw new ArgumentNullException(nameof(plan))).ExtractMoveCandidates())
    {
    }

    public IReadOnlyList<ConfirmedMove> ConfirmedMoves => _confirmed;

    public IReadOnlyList<TerraformAddress> RemainingDeletes =>
        _deletes
            .Where(address => !_confirmedDeletes.Contains(address) && !_skippedDeletes.Contains(address))
            .ToArray();

    public IReadOnlyList<TerraformAddress> RemainingCreates =>
        _creates.Where(address => !_confirmedCreates.Contains(address)).ToArray();

    public IReadOnlyList<TerraformAddress> SkippedDeletes =>
        _deletes.Where(_skippedDeletes.Contains).ToArray();

    public IReadOnlyList<MoveProposal> CurrentProposals
    {
        get
        {
            return ProposalEngine
                .Propose(RemainingDeletes, RemainingCreates)
                .Where(proposal => !_rejected.Contains(Pair(proposal.From, proposal.To)))
                .ToArray();
        }
    }

    public IReadOnlyList<MoveProposal> ProposalsFor(TerraformAddress from)
    {
        ArgumentNullException.ThrowIfNull(from);

        if (!RemainingDeletes.Contains(from))
        {
            return [];
        }

        return ProposalEngine
            .Propose([from], RemainingCreates)
            .Where(proposal => !_rejected.Contains(Pair(proposal.From, proposal.To)))
            .ToArray();
    }

    public ConfirmationResult Confirm(MoveProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return Confirm(proposal.From, proposal.To);
    }

    /// <summary>
    /// Confirms a proposed or manually selected pair. A manual pair may have no
    /// structural evidence; it must still be a delete/create pair in the same
    /// resource mode.
    /// </summary>
    public ConfirmationResult Confirm(TerraformAddress from, TerraformAddress to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (!_deleteSet.Contains(from))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.UnknownDeleteAddress,
                $"'{from}' is not a pure delete in this plan.");
        }

        if (_confirmedDeletes.Contains(from))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.AlreadyConfirmed,
                $"The delete address '{from}' has already been confirmed.");
        }

        if (_skippedDeletes.Contains(from))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.DeleteAddressSkipped,
                $"The delete address '{from}' has been skipped.");
        }

        if (!_createSet.Contains(to))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.UnknownCreateAddress,
                $"'{to}' is not a pure create in this plan.");
        }

        if (_confirmedCreates.Contains(to))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.AlreadyConfirmed,
                $"The create address '{to}' has already been confirmed.");
        }

        if (from.Mode != to.Mode)
        {
            return ConfirmationResult.Fail(
                ConfirmationError.IncompatibleResourceMode,
                "Terraform cannot move a managed resource to or from a data source.");
        }

        if (from.Equals(to))
        {
            return ConfirmationResult.Fail(
                ConfirmationError.SameAddress,
                "The delete and create addresses are identical.");
        }

        var evidence = ProposalEngine.Classify(from, to);
        var confirmed = new ConfirmedMove(
            from,
            to,
            evidence,
            RequiresProviderConfirmation:
                evidence?.RequiresProviderConfirmation == true
                || !string.Equals(from.Type, to.Type, StringComparison.Ordinal));

        _confirmedDeletes.Add(from);
        _confirmedCreates.Add(to);
        _rejected.Remove(Pair(from, to));
        _confirmed.Add(confirmed);

        return ConfirmationResult.Ok(confirmed);
    }

    public bool RejectProposal(TerraformAddress from, TerraformAddress to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (!RemainingDeletes.Contains(from) || !RemainingCreates.Contains(to))
        {
            return false;
        }

        return _rejected.Add(Pair(from, to));
    }

    public bool SkipDelete(TerraformAddress from)
    {
        ArgumentNullException.ThrowIfNull(from);

        if (!RemainingDeletes.Contains(from))
        {
            return false;
        }

        return _skippedDeletes.Add(from);
    }

    public bool UnskipDelete(TerraformAddress from)
    {
        ArgumentNullException.ThrowIfNull(from);
        return _skippedDeletes.Remove(from);
    }

    private static (TerraformAddress From, TerraformAddress To) Pair(
        TerraformAddress from,
        TerraformAddress to)
    {
        return (from, to);
    }
}
