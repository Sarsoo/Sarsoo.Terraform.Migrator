using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Matching;

/// <summary>
/// A suggested pairing of a deleted address with a created address. It is only
/// a suggestion until it is confirmed by the user.
/// </summary>
public sealed record MoveProposal(
    TerraformAddress From,
    TerraformAddress To,
    MoveEvidence Evidence);
