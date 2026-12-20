using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Planning;

/// <summary>
/// The resource changes from a Terraform plan, independent of how the plan was
/// obtained or deserialized.
/// </summary>
public sealed class PlanSnapshot
{
    private readonly PlanResourceChange[] _changes;

    public PlanSnapshot(IEnumerable<PlanResourceChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        _changes = changes.ToArray();

        foreach (var change in _changes)
        {
            ArgumentNullException.ThrowIfNull(change);
        }
    }

    public IReadOnlyList<PlanResourceChange> Changes => _changes;

    public MoveCandidateSet ExtractMoveCandidates()
    {
        var deletes = new List<TerraformAddress>();
        var creates = new List<TerraformAddress>();
        var problems = new List<PlanExtractionProblem>();

        foreach (var change in _changes)
        {
            AddressRole role;
            if (IsSingleAction(change.Actions, "delete"))
            {
                role = AddressRole.Delete;
            }
            else if (IsSingleAction(change.Actions, "create"))
            {
                role = AddressRole.Create;
            }
            else
            {
                // Updates, no-ops, reads, and same-address replacements are not
                // address migrations. A no-op or replacement that follows an
                // existing move is therefore excluded here as well.
                continue;
            }

            // Entries with previous_address are deliberately still candidates.
            // When an existing move A -> B is simulated and the configuration has
            // since moved B -> C, Terraform reports a pure delete at B with
            // previous_address = A plus a pure create at C. B is the old endpoint
            // needed to propose the next link in the chain.

            try
            {
                var address = TerraformAddressParser.Parse(change.Address);
                if (role == AddressRole.Delete)
                {
                    deletes.Add(address);
                }
                else
                {
                    creates.Add(address);
                }
            }
            catch (FormatException exception)
            {
                problems.Add(new PlanExtractionProblem(role, change.Address, exception.Message));
            }
        }

        return new MoveCandidateSet(
            DistinctInOrder(deletes),
            DistinctInOrder(creates),
            problems);
    }

    private static bool IsSingleAction(IReadOnlyList<string> actions, string expected)
    {
        return actions.Count == 1
            && string.Equals(actions[0], expected, StringComparison.Ordinal);
    }

    private static TerraformAddress[] DistinctInOrder(IEnumerable<TerraformAddress> addresses)
    {
        var seen = new HashSet<TerraformAddress>();
        return addresses.Where(seen.Add).ToArray();
    }
}
