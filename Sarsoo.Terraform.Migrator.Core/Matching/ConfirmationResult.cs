using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Matching;

public enum ConfirmationError
{
    None,
    UnknownDeleteAddress,
    UnknownCreateAddress,
    AlreadyConfirmed,
    DeleteAddressSkipped,
    IncompatibleResourceMode,
    SameAddress,
}

public sealed record ConfirmationResult(
    bool Success,
    ConfirmationError Error,
    string Message,
    ConfirmedMove? ConfirmedMove)
{
    public static ConfirmationResult Ok(ConfirmedMove move)
    {
        return new ConfirmationResult(true, ConfirmationError.None, string.Empty, move);
    }

    public static ConfirmationResult Fail(ConfirmationError error, string message)
    {
        return new ConfirmationResult(false, error, message, null);
    }
}

public sealed record ConfirmedMove(
    TerraformAddress From,
    TerraformAddress To,
    MoveEvidence? Evidence,
    bool RequiresProviderConfirmation);
