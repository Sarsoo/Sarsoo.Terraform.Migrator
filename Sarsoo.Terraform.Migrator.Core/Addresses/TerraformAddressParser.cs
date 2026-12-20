using System.Globalization;
using System.Text;

namespace Sarsoo.Terraform.Migrator.Core.Addresses;

public static class TerraformAddressParser
{
    public static TerraformAddress Parse(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (string.IsNullOrWhiteSpace(address))
        {
            throw new FormatException("A Terraform address cannot be empty.");
        }

        var position = 0;
        var modules = new List<ModuleStep>();

        while (true)
        {
            var first = ReadIdentifier(address, ref position);

            if (first == "module")
            {
                Expect(address, ref position, '.');
                var moduleName = ReadIdentifier(address, ref position);
                var moduleKey = TryReadKey(address, ref position);
                modules.Add(new ModuleStep(moduleName, moduleKey));

                if (position == address.Length)
                {
                    throw Error(address, position, "expected a resource address after the module path");
                }

                Expect(address, ref position, '.');
                continue;
            }

            var mode = ResourceMode.Managed;
            var type = first;

            if (first == "data")
            {
                mode = ResourceMode.Data;
                Expect(address, ref position, '.');
                type = ReadIdentifier(address, ref position);
            }

            Expect(address, ref position, '.');
            var name = ReadIdentifier(address, ref position);
            var key = TryReadKey(address, ref position);

            if (position != address.Length)
            {
                throw Error(address, position, "unexpected trailing characters");
            }

            return new TerraformAddress(modules, mode, type, name, key);
        }
    }

    private static string ReadIdentifier(string address, ref int position)
    {
        var start = position;

        while (position < address.Length)
        {
            var character = address[position];
            if (character is '.' or '[' or ']' or '"' || char.IsWhiteSpace(character))
            {
                break;
            }

            position++;
        }

        if (position == start)
        {
            throw Error(address, position, "expected an identifier");
        }

        return address[start..position];
    }

    private static void Expect(string address, ref int position, char expected)
    {
        if (position >= address.Length || address[position] != expected)
        {
            throw Error(address, position, $"expected '{expected}'");
        }

        position++;
    }

    private static InstanceKey TryReadKey(string address, ref int position)
    {
        if (position >= address.Length || address[position] != '[')
        {
            return InstanceKey.None;
        }

        position++;
        if (position >= address.Length)
        {
            throw Error(address, position, "expected a key inside '[...]'");
        }

        if (address[position] == '"')
        {
            var value = ReadQuotedString(address, ref position);
            Expect(address, ref position, ']');
            return InstanceKey.String(value);
        }

        var start = position;
        while (position < address.Length && char.IsAsciiDigit(address[position]))
        {
            position++;
        }

        if (position == start)
        {
            throw Error(address, position, "expected a non-negative integer or quoted string key");
        }

        var digits = address[start..position];
        Expect(address, ref position, ']');

        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var integer) || integer < 0)
        {
            throw Error(address, start, $"invalid integer key '{digits}'");
        }

        return InstanceKey.Integer(integer);
    }

    private static string ReadQuotedString(string address, ref int position)
    {
        Expect(address, ref position, '"');
        var builder = new StringBuilder();

        while (position < address.Length)
        {
            var character = address[position++];

            if (character == '"')
            {
                return builder.ToString();
            }

            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }

            if (position >= address.Length)
            {
                throw Error(address, position, "unterminated escape sequence");
            }

            var escaped = address[position++];
            switch (escaped)
            {
                case '"':
                    builder.Append('"');
                    break;
                case '\\':
                    builder.Append('\\');
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'b':
                    builder.Append('\b');
                    break;
                case 'f':
                    builder.Append('\f');
                    break;
                case 'u':
                    if (position + 4 > address.Length
                        || !ushort.TryParse(address.AsSpan(position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var codeUnit))
                    {
                        throw Error(address, position, "invalid unicode escape sequence");
                    }

                    builder.Append((char)codeUnit);
                    position += 4;
                    break;
                default:
                    throw Error(address, position - 1, $"unsupported escape sequence '\\{escaped}'");
            }
        }

        throw Error(address, position, "unterminated quoted key");
    }

    private static FormatException Error(string address, int position, string message)
    {
        return new FormatException($"Invalid Terraform address '{address}' at position {position}: {message}.");
    }
}
