namespace Sarsoo.Terraform.Migrator.Core.Addresses;

public sealed record ModuleStep
{
    public ModuleStep(string name, InstanceKey key = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (name.IndexOfAny(['.', '[', ']', '"']) >= 0 || name.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException($"'{name}' is not a valid module call name.", nameof(name));
        }

        Name = name;
        Key = key;
    }

    public string Name { get; }

    public InstanceKey Key { get; }
}
