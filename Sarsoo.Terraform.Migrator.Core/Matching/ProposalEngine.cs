using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Matching;

/// <summary>
/// Produces address-only suggestions. It never selects one of several possible
/// matches; the caller presents them to the user for confirmation.
/// </summary>
public static class ProposalEngine
{
    private static readonly IReadOnlyDictionary<MoveEvidenceKind, int> Priority =
        new Dictionary<MoveEvidenceKind, int>
        {
            [MoveEvidenceKind.ResourceRenamed] = 0,
            [MoveEvidenceKind.ModuleRenamed] = 1,
            [MoveEvidenceKind.ModuleRelocated] = 2,
            [MoveEvidenceKind.RenamedAndRelocated] = 3,
            [MoveEvidenceKind.InstanceKeyChanged] = 4,
            [MoveEvidenceKind.ResourceTypeChanged] = 5,
        };

    public static IReadOnlyList<MoveProposal> Propose(
        IEnumerable<TerraformAddress> deletes,
        IEnumerable<TerraformAddress> creates)
    {
        ArgumentNullException.ThrowIfNull(deletes);
        ArgumentNullException.ThrowIfNull(creates);

        var deleteList = deletes.Distinct().ToArray();
        var createList = creates.Distinct().ToArray();
        var proposals = new List<MoveProposal>();

        foreach (var from in deleteList)
        {
            foreach (var to in createList)
            {
                var evidence = Classify(from, to);
                if (evidence is not null)
                {
                    proposals.Add(new MoveProposal(from, to, evidence));
                }
            }
        }

        return proposals
            .OrderBy(proposal => Priority[proposal.Evidence.Kind])
            .ThenBy(proposal => proposal.From.ToCanonicalString(), StringComparer.Ordinal)
            .ThenBy(proposal => proposal.To.ToCanonicalString(), StringComparer.Ordinal)
            .ToArray();
    }

    public static MoveEvidence? Classify(TerraformAddress from, TerraformAddress to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (from.Equals(to) || from.Mode != to.Mode)
        {
            return null;
        }

        var sameModules = ModulesEqual(from.Modules, to.Modules);
        var sameType = string.Equals(from.Type, to.Type, StringComparison.Ordinal);
        var sameName = string.Equals(from.Name, to.Name, StringComparison.Ordinal);
        var sameKey = from.Key == to.Key;

        if (sameModules)
        {
            if (sameType && sameKey && !sameName)
            {
                return Evidence(
                    MoveEvidenceKind.ResourceRenamed,
                    $"resource name changed from '{from.Name}' to '{to.Name}' within the same module instance");
            }

            if (sameType && sameName && !sameKey)
            {
                return Evidence(
                    MoveEvidenceKind.InstanceKeyChanged,
                    "instance key changed on the same resource configuration");
            }

            if (sameName && sameKey && !sameType)
            {
                return Evidence(
                    MoveEvidenceKind.ResourceTypeChanged,
                    $"resource type changed from '{from.Type}' to '{to.Type}'; provider support is required");
            }

            return null;
        }

        if (sameType && sameName && sameKey)
        {
            if (IsModuleRename(from.Modules, to.Modules))
            {
                return Evidence(
                    MoveEvidenceKind.ModuleRenamed,
                    "module call name changed while the resource address and keys stayed the same");
            }

            return Evidence(
                MoveEvidenceKind.ModuleRelocated,
                "module path changed while the resource address and keys stayed the same");
        }

        if (sameType && sameKey && !sameName)
        {
            return Evidence(
                MoveEvidenceKind.RenamedAndRelocated,
                "resource name and module path changed while the resource type and key stayed the same");
        }

        return null;
    }

    private static MoveEvidence Evidence(MoveEvidenceKind kind, string description)
    {
        return new MoveEvidence(kind, description);
    }

    private static bool ModulesEqual(
        IReadOnlyList<ModuleStep> left,
        IReadOnlyList<ModuleStep> right)
    {
        return left.SequenceEqual(right);
    }

    private static bool IsModuleRename(
        IReadOnlyList<ModuleStep> left,
        IReadOnlyList<ModuleStep> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        var nameChanged = false;
        for (var index = 0; index < left.Count; index++)
        {
            if (left[index].Key != right[index].Key)
            {
                return false;
            }

            if (!string.Equals(left[index].Name, right[index].Name, StringComparison.Ordinal))
            {
                nameChanged = true;
            }
        }

        return nameChanged;
    }
}
