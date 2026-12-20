using System.Globalization;
using System.Text;
using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Output;

/// <summary>
/// Renders a Terraform address as an HCL traversal expression suitable for the
/// <c>from</c> and <c>to</c> arguments of a <c>moved</c> block.
/// </summary>
public static class HclAddressRenderer
{
    public static string Render(TerraformAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        var builder = new StringBuilder();

        foreach (var module in address.Modules)
        {
            ValidateIdentifier(module.Name, "module call name", address);
            builder.Append("module.");
            builder.Append(module.Name);
            AppendKey(builder, module.Key, address);
            builder.Append('.');
        }

        if (address.Mode == ResourceMode.Data)
        {
            builder.Append("data.");
        }

        ValidateIdentifier(address.Type, "resource type", address);
        ValidateIdentifier(address.Name, "resource name", address);

        builder.Append(address.Type);
        builder.Append('.');
        builder.Append(address.Name);
        AppendKey(builder, address.Key, address);

        return builder.ToString();
    }

    private static void AppendKey(
        StringBuilder builder,
        InstanceKey key,
        TerraformAddress address)
    {
        switch (key.Kind)
        {
            case InstanceKeyKind.None:
                return;
            case InstanceKeyKind.Integer:
                builder.Append('[');
                builder.Append(key.IntegerValue.ToString(CultureInfo.InvariantCulture));
                builder.Append(']');
                return;
            case InstanceKeyKind.String:
                builder.Append("[\"");
                AppendEscapedString(builder, key.StringValue!, address);
                builder.Append("\"]");
                return;
            default:
                throw new InvalidOperationException($"Unknown instance key kind '{key.Kind}'.");
        }
    }

    private static void AppendEscapedString(
        StringBuilder builder,
        string value,
        TerraformAddress address)
    {
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];

            if (char.IsHighSurrogate(character))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                {
                    throw CannotRender(
                        address,
                        "a string key contains an unpaired UTF-16 high surrogate");
                }

                builder.Append(character);
                builder.Append(value[++index]);
                continue;
            }

            if (char.IsLowSurrogate(character))
            {
                throw CannotRender(
                    address,
                    "a string key contains an unpaired UTF-16 low surrogate");
            }

            switch (character)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '$' when index + 1 < value.Length && value[index + 1] == '{':
                    builder.Append("$${");
                    index++;
                    break;
                case '%' when index + 1 < value.Length && value[index + 1] == '{':
                    builder.Append("%%{");
                    index++;
                    break;
                default:
                    if (char.IsControl(character))
                    {
                        builder.Append("\\u");
                        builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }
    }

    private static void ValidateIdentifier(
        string value,
        string component,
        TerraformAddress address)
    {
        if (HclIdentifier.IsValid(value))
        {
            return;
        }

        throw CannotRender(
            address,
            $"{component} '{value}' is not a valid HCL identifier");
    }

    private static FormatException CannotRender(
        TerraformAddress address,
        string reason)
    {
        return new FormatException(
            $"Cannot render Terraform address '{address.ToCanonicalString()}' as HCL: {reason}.");
    }
}
