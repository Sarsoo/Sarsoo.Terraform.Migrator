using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Planning;

public enum AddressRole
{
    Delete,
    Create,
}

public sealed record PlanExtractionProblem(AddressRole Role, string Address, string Message);

/// <summary>
/// The pure deletes and pure creates that can participate in address moves.
/// </summary>
public sealed class MoveCandidateSet
{
    public MoveCandidateSet(
        IEnumerable<TerraformAddress> deletes,
        IEnumerable<TerraformAddress> creates,
        IEnumerable<PlanExtractionProblem>? problems = null)
    {
        ArgumentNullException.ThrowIfNull(deletes);
        ArgumentNullException.ThrowIfNull(creates);

        Deletes = deletes.ToArray();
        Creates = creates.ToArray();
        Problems = problems?.ToArray() ?? [];
    }

    public IReadOnlyList<TerraformAddress> Deletes { get; }

    public IReadOnlyList<TerraformAddress> Creates { get; }

    public IReadOnlyList<PlanExtractionProblem> Problems { get; }
}
