namespace Sarsoo.Terraform.Migrator.Core.Addresses;

public enum InstanceKeyKind
{
    None,
    Integer,
    String,
}

/// <summary>
/// The expansion key of a resource instance or module call. Integer keys from
/// <c>count</c> and string keys from <c>for_each</c> are deliberately distinct.
/// </summary>
public readonly record struct InstanceKey
{
    private InstanceKey(InstanceKeyKind kind, long integerValue, string? stringValue)
    {
        Kind = kind;
        IntegerValue = integerValue;
        StringValue = stringValue;
    }

    public static InstanceKey None => default;

    public InstanceKeyKind Kind { get; }

    public long IntegerValue { get; }

    public string? StringValue { get; }

    public static InstanceKey Integer(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        return new InstanceKey(InstanceKeyKind.Integer, value, null);
    }

    public static InstanceKey String(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new InstanceKey(InstanceKeyKind.String, 0, value);
    }
}
