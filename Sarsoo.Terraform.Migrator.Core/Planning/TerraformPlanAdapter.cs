using System.Text.Json;
using Sarsoo.Terraform.JsonOutput;
using Sarsoo.Terraform.JsonOutput.Plan;
using Sarsoo.Terraform.MachineReadableUI;
using Sarsoo.Terraform.Migrator.Core.Planning;

namespace Sarsoo.Terraform.Migrator.Core.Terraform;

/// <summary>
/// Deserializes <c>terraform show -json</c> output into the Sarsoo.Terraform
/// plan model and maps it to the migrator's pure plan snapshot.
/// </summary>
public static class TerraformPlanAdapter
{
    public static PlanRepresentation Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            return JsonSerializer.Deserialize(
                    json,
                    JsonOutputContext.Default.PlanRepresentation)
                ?? throw new FormatException("Terraform plan JSON was empty.");
        }
        catch (JsonException exception)
        {
            throw new FormatException(
                $"Terraform plan JSON could not be read: {exception.Message}",
                exception);
        }
    }

    public static PlanSnapshot ToSnapshot(PlanRepresentation plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Errored)
        {
            throw new InvalidOperationException("Terraform plan reported an error.");
        }

        var changes = new List<PlanResourceChange>();

        foreach (var change in plan.ResourceChanges ?? [])
        {
            if (change is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(change.Address))
            {
                throw new FormatException(
                    "Terraform plan contains a resource change without an address.");
            }

            var actions = change.Change?.Actions?
                .Select(ToTerraformAction)
                .ToArray() ?? [];

            changes.Add(new PlanResourceChange(
                change.Address,
                actions,
                change.PreviousAddress));
        }

        return new PlanSnapshot(changes);
    }

    private static string ToTerraformAction(ResourceAction action)
    {
        return action switch
        {
            ResourceAction.NoOp => "no-op",
            ResourceAction.Create => "create",
            ResourceAction.Read => "read",
            ResourceAction.Start => "start",
            ResourceAction.Open => "open",
            ResourceAction.Close => "close",
            ResourceAction.Update => "update",
            ResourceAction.Replace => "replace",
            ResourceAction.Delete => "delete",
            ResourceAction.Move => "move",
            ResourceAction.Import => "import",
            ResourceAction.Remove => "remove",
            ResourceAction.Forget => "forget",
            _ => throw new InvalidOperationException(
                $"Unknown Terraform resource action '{action}'."),
        };
    }
}
