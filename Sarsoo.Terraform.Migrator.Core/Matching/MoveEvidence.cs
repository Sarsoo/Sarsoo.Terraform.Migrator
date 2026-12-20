namespace Sarsoo.Terraform.Migrator.Core.Matching;

public enum MoveEvidenceKind
{
    ResourceRenamed,
    ModuleRenamed,
    ModuleRelocated,
    RenamedAndRelocated,
    InstanceKeyChanged,
    ResourceTypeChanged,
}

public sealed record MoveEvidence(MoveEvidenceKind Kind, string Description)
{
    public bool RequiresProviderConfirmation => Kind == MoveEvidenceKind.ResourceTypeChanged;
}
