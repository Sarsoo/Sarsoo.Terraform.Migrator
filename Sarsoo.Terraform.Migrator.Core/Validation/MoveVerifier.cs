using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Output;
using Sarsoo.Terraform.Migrator.Core.Planning;

namespace Sarsoo.Terraform.Migrator.Core.Validation;

public sealed record MoveVerificationResult(
    ConfirmedMove Move,
    bool Verified,
    string? PreviousAddress,
    string Message);

/// <summary>
/// Checks a verification plan for evidence that each newly confirmed move was
/// applied by Terraform. Updates and replacements at the destination are fine;
/// the required evidence is a matching previous_address chain.
/// </summary>
public static class MoveVerifier
{
    public static IReadOnlyList<MoveVerificationResult> Verify(
        PlanSnapshot plan,
        IEnumerable<ConfirmedMove> moves,
        IEnumerable<ExistingMovedBlock> history)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(history);

        var predecessors = BuildPredecessors(history);
        var changesByAddress = BuildChangesByAddress(plan);
        var results = new List<MoveVerificationResult>();

        foreach (var move in moves)
        {
            ArgumentNullException.ThrowIfNull(move);

            if (!changesByAddress.TryGetValue(move.To, out var changes)
                || changes.Count == 0)
            {
                results.Add(new MoveVerificationResult(
                    move,
                    Verified: false,
                    PreviousAddress: null,
                    Message: $"plan does not contain resource address '{move.To}'"));
                continue;
            }

            var expectedOrigins = CollectOrigins(move.From, predecessors);
            var match = FindMatchingOrigin(changes, expectedOrigins);

            if (match is not null)
            {
                results.Add(new MoveVerificationResult(
                    move,
                    Verified: true,
                    PreviousAddress: match.Value.Address.ToCanonicalString(),
                    Message: $"previous_address = {match.Value.Address}"));
                continue;
            }

            var observedPreviousAddress = changes
                .Where(change => change.PreviousAddress is not null)
                .Select(change => change.PreviousAddress!)
                .FirstOrDefault();

            var message = observedPreviousAddress is null
                ? $"plan shows '{move.To}' without a previous_address"
                : $"plan shows previous_address '{observedPreviousAddress}' for '{move.To}', "
                    + $"but expected one of: {string.Join(", ", expectedOrigins.OrderBy(address => address.ToCanonicalString(), StringComparer.Ordinal))}";

            results.Add(new MoveVerificationResult(
                move,
                Verified: false,
                PreviousAddress: observedPreviousAddress,
                Message: message));
        }

        return results;
    }

    private static Dictionary<TerraformAddress, List<TerraformAddress>> BuildPredecessors(
        IEnumerable<ExistingMovedBlock> history)
    {
        var predecessors = new Dictionary<TerraformAddress, List<TerraformAddress>>();

        foreach (var pair in history)
        {
            ArgumentNullException.ThrowIfNull(pair);

            if (!predecessors.TryGetValue(pair.To, out var fromAddresses))
            {
                fromAddresses = [];
                predecessors.Add(pair.To, fromAddresses);
            }

            fromAddresses.Add(pair.From);
        }

        return predecessors;
    }

    private static Dictionary<TerraformAddress, List<PlanResourceChange>> BuildChangesByAddress(
        PlanSnapshot plan)
    {
        var changesByAddress = new Dictionary<TerraformAddress, List<PlanResourceChange>>();

        foreach (var change in plan.Changes)
        {
            TerraformAddress address;
            try
            {
                address = TerraformAddressParser.Parse(change.Address);
            }
            catch (FormatException)
            {
                continue;
            }

            if (!changesByAddress.TryGetValue(address, out var changes))
            {
                changes = [];
                changesByAddress.Add(address, changes);
            }

            changes.Add(change);
        }

        return changesByAddress;
    }

    private static HashSet<TerraformAddress> CollectOrigins(
        TerraformAddress from,
        IReadOnlyDictionary<TerraformAddress, List<TerraformAddress>> predecessors)
    {
        var origins = new HashSet<TerraformAddress> { from };
        var pending = new Queue<TerraformAddress>();
        pending.Enqueue(from);

        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (!predecessors.TryGetValue(current, out var priorAddresses))
            {
                continue;
            }

            foreach (var prior in priorAddresses)
            {
                if (origins.Add(prior))
                {
                    pending.Enqueue(prior);
                }
            }
        }

        return origins;
    }

    private static (TerraformAddress Address, PlanResourceChange Change)? FindMatchingOrigin(
        IEnumerable<PlanResourceChange> changes,
        IReadOnlySet<TerraformAddress> expectedOrigins)
    {
        foreach (var change in changes)
        {
            if (change.PreviousAddress is null)
            {
                continue;
            }

            TerraformAddress previous;
            try
            {
                previous = TerraformAddressParser.Parse(change.PreviousAddress);
            }
            catch (FormatException)
            {
                continue;
            }

            if (expectedOrigins.Contains(previous))
            {
                return (previous, change);
            }
        }

        return null;
    }
}
