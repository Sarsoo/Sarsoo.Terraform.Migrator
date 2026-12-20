using System.Text;

namespace Sarsoo.Terraform.Migrator.Core.Addresses;

public enum ResourceMode
{
    Managed,
    Data,
}

/// <summary>
/// A concrete or pattern address for a Terraform resource. Module steps and the
/// resource may carry expansion keys; pattern addresses intentionally omit them.
/// </summary>
public sealed class TerraformAddress : IEquatable<TerraformAddress>
{
    private readonly ModuleStep[] _modules;
    private readonly int _hashCode;

    public TerraformAddress(
        IEnumerable<ModuleStep> modules,
        ResourceMode mode,
        string type,
        string name,
        InstanceKey key = default)
    {
        ArgumentNullException.ThrowIfNull(modules);
        _modules = modules.ToArray();

        foreach (var module in _modules)
        {
            ArgumentNullException.ThrowIfNull(module);
        }

        ValidateIdentifier(type, nameof(type));
        ValidateIdentifier(name, nameof(name));

        Mode = mode;
        Type = type;
        Name = name;
        Key = key;

        var hash = new HashCode();
        foreach (var module in _modules)
        {
            hash.Add(module);
        }

        hash.Add(mode);
        hash.Add(type, StringComparer.Ordinal);
        hash.Add(name, StringComparer.Ordinal);
        hash.Add(key);
        _hashCode = hash.ToHashCode();
    }

    public IReadOnlyList<ModuleStep> Modules => _modules;

    public ResourceMode Mode { get; }

    public string Type { get; }

    public string Name { get; }

    public InstanceKey Key { get; }

    public string ToCanonicalString()
    {
        var builder = new StringBuilder();

        foreach (var module in _modules)
        {
            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            builder.Append("module.");
            builder.Append(module.Name);
            AppendKey(builder, module.Key);
        }

        if (builder.Length > 0)
        {
            builder.Append('.');
        }

        if (Mode == ResourceMode.Data)
        {
            builder.Append("data.");
        }

        builder.Append(Type);
        builder.Append('.');
        builder.Append(Name);
        AppendKey(builder, Key);

        return builder.ToString();
    }

    public override string ToString() => ToCanonicalString();

    public bool Equals(TerraformAddress? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || _hashCode != other._hashCode)
        {
            return false;
        }

        return Mode == other.Mode
            && Key == other.Key
            && StringComparer.Ordinal.Equals(Type, other.Type)
            && StringComparer.Ordinal.Equals(Name, other.Name)
            && _modules.AsSpan().SequenceEqual(other._modules);
    }

    public override bool Equals(object? obj) => Equals(obj as TerraformAddress);

    public override int GetHashCode() => _hashCode;

    private static void AppendKey(StringBuilder builder, InstanceKey key)
    {
        switch (key.Kind)
        {
            case InstanceKeyKind.None:
                return;
            case InstanceKeyKind.Integer:
                builder.Append('[');
                builder.Append(key.IntegerValue);
                builder.Append(']');
                return;
            case InstanceKeyKind.String:
                builder.Append("[\"");
                AppendEscapedString(builder, key.StringValue!);
                builder.Append("\"]");
                return;
            default:
                throw new InvalidOperationException($"Unknown instance key kind '{key.Kind}'.");
        }
    }

    private static void AppendEscapedString(StringBuilder builder, string value)
    {
        foreach (var character in value)
        {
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
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                default:
                    if (char.IsControl(character))
                    {
                        builder.Append($"\\u{(int)character:x4}");
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }
    }

    private static void ValidateIdentifier(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);

        if (value.IndexOfAny(['.', '[', ']', '"']) >= 0 || value.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException($"'{value}' is not a valid Terraform identifier.", parameterName);
        }
    }
}
