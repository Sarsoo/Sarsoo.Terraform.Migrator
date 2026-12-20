namespace Sarsoo.Terraform.Migrator.Core.Planning;

/// <summary>
/// The address and planned actions for one entry in Terraform's
/// <c>resource_changes</c>. Action names use Terraform's JSON spelling.
/// </summary>
public sealed record PlanResourceChange
{
    public PlanResourceChange(
        string address,
        IReadOnlyList<string> actions,
        string? previousAddress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(actions);

        Address = address;
        Actions = actions.ToArray();
        PreviousAddress = string.IsNullOrWhiteSpace(previousAddress) ? null : previousAddress;
    }

    public string Address { get; }

    public IReadOnlyList<string> Actions { get; }

    public string? PreviousAddress { get; }
}
