using System.Buffers;
using System.Globalization;
using System.Text;
using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Output;

public sealed record ExistingMovedBlock(
    TerraformAddress From,
    TerraformAddress To);

/// <summary>
/// Reads the generated file's supported subset of HCL: comments, whitespace,
/// and <c>moved</c> blocks containing <c>from</c> and <c>to</c> traversals.
/// Unsupported syntax is rejected so an incremental write never guesses about
/// existing history.
/// </summary>
public static class ExistingMovedBlockReader
{
    public static IReadOnlyList<ExistingMovedBlock> Read(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var cursor = new Cursor(content);
        var blocks = new List<ExistingMovedBlock>();

        while (true)
        {
            cursor.SkipTrivia();
            if (cursor.AtEnd)
            {
                return blocks;
            }

            var keyword = cursor.ReadIdentifier();
            if (!string.Equals(keyword, "moved", StringComparison.Ordinal))
            {
                throw cursor.Error($"unsupported top-level construct '{keyword}'");
            }

            cursor.Expect('{');

            TerraformAddress? from = null;
            TerraformAddress? to = null;

            while (true)
            {
                cursor.SkipTrivia();
                if (cursor.AtEnd)
                {
                    throw cursor.Error("unterminated moved block");
                }

                if (cursor.PeekCharacter() == '}')
                {
                    cursor.Advance();
                    break;
                }

                var attribute = cursor.ReadIdentifier();
                if (string.Equals(attribute, "from", StringComparison.Ordinal))
                {
                    if (from is not null)
                    {
                        throw cursor.Error("duplicate 'from' attribute in moved block");
                    }

                    cursor.Expect('=');
                    from = cursor.ReadAddress();
                }
                else if (string.Equals(attribute, "to", StringComparison.Ordinal))
                {
                    if (to is not null)
                    {
                        throw cursor.Error("duplicate 'to' attribute in moved block");
                    }

                    cursor.Expect('=');
                    to = cursor.ReadAddress();
                }
                else
                {
                    throw cursor.Error($"unsupported attribute '{attribute}' in moved block");
                }
            }

            if (from is null)
            {
                throw cursor.Error("moved block is missing a 'from' attribute");
            }

            if (to is null)
            {
                throw cursor.Error("moved block is missing a 'to' attribute");
            }

            blocks.Add(new ExistingMovedBlock(from, to));
        }
    }

    private sealed class Cursor
    {
        private readonly string _text;
        private int _position;

        public Cursor(string text)
        {
            _text = text;
        }

        public bool AtEnd => _position >= _text.Length;

        public char PeekCharacter() => _text[_position];

        public void Advance() => _position++;

        public void SkipTrivia()
        {
            while (!AtEnd)
            {
                var character = _text[_position];

                if (char.IsWhiteSpace(character))
                {
                    _position++;
                    continue;
                }

                if (character == '#')
                {
                    SkipLineComment();
                    continue;
                }

                if (character == '/'
                    && _position + 1 < _text.Length
                    && _text[_position + 1] == '/')
                {
                    SkipLineComment();
                    continue;
                }

                if (character == '/'
                    && _position + 1 < _text.Length
                    && _text[_position + 1] == '*')
                {
                    var end = _text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        throw Error("unterminated block comment");
                    }

                    _position = end + 2;
                    continue;
                }

                return;
            }
        }

        public void Expect(char expected)
        {
            SkipTrivia();

            if (AtEnd || _text[_position] != expected)
            {
                throw Error($"expected '{expected}'");
            }

            _position++;
        }

        public string ReadIdentifier()
        {
            SkipTrivia();

            if (AtEnd)
            {
                throw Error("expected an identifier");
            }

            var start = _position;
            var first = DecodeRune();
            if (!HclIdentifier.IsStart(first.Rune))
            {
                throw Error("expected an identifier");
            }

            _position += first.Consumed;

            while (!AtEnd)
            {
                var rune = DecodeRune();
                if (!HclIdentifier.IsContinuation(rune.Rune))
                {
                    break;
                }

                _position += rune.Consumed;
            }

            return _text[start.._position];
        }

        public TerraformAddress ReadAddress()
        {
            var modules = new List<ModuleStep>();
            var token = ReadIdentifier();

            while (string.Equals(token, "module", StringComparison.Ordinal))
            {
                Expect('.');
                var moduleName = ReadIdentifier();
                var moduleKey = ReadOptionalKey();
                modules.Add(new ModuleStep(moduleName, moduleKey));
                Expect('.');
                token = ReadIdentifier();
            }

            var mode = ResourceMode.Managed;
            var type = token;
            if (string.Equals(token, "data", StringComparison.Ordinal))
            {
                mode = ResourceMode.Data;
                Expect('.');
                type = ReadIdentifier();
            }

            Expect('.');
            var name = ReadIdentifier();
            var key = ReadOptionalKey();

            return new TerraformAddress(modules, mode, type, name, key);
        }

        public FormatException Error(string message)
        {
            return new FormatException(
                $"Invalid moved block file at position {_position}: {message}.");
        }

        private InstanceKey ReadOptionalKey()
        {
            if (AtEnd || _text[_position] != '[')
            {
                return InstanceKey.None;
            }

            _position++;
            SkipTrivia();

            if (AtEnd)
            {
                throw Error("expected a key inside '[...]'");
            }

            if (_text[_position] == '"')
            {
                var value = ReadQuotedString();
                Expect(']');
                return InstanceKey.String(value);
            }

            var start = _position;
            while (!AtEnd && char.IsAsciiDigit(_text[_position]))
            {
                _position++;
            }

            if (_position == start)
            {
                throw Error("expected a non-negative integer or quoted string key");
            }

            var digits = _text[start.._position];
            if (!long.TryParse(
                    digits,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var integer)
                || integer < 0)
            {
                throw Error($"invalid integer key '{digits}'");
            }

            Expect(']');
            return InstanceKey.Integer(integer);
        }

        private string ReadQuotedString()
        {
            _position++;
            var builder = new StringBuilder();

            while (!AtEnd)
            {
                var character = _text[_position];

                if (character == '"')
                {
                    _position++;
                    return builder.ToString();
                }

                if (character == '\\')
                {
                    _position++;
                    ReadEscape(builder);
                    continue;
                }

                if (character is '\n' or '\r')
                {
                    throw Error("unterminated string key");
                }

                if (character == '$')
                {
                    if (Matches("$${"))
                    {
                        builder.Append("${");
                        _position += 3;
                        continue;
                    }

                    if (Matches("${"))
                    {
                        throw Error("template interpolation is not supported in moved addresses");
                    }

                    builder.Append('$');
                    _position++;
                    continue;
                }

                if (character == '%')
                {
                    if (Matches("%%{"))
                    {
                        builder.Append("%{");
                        _position += 3;
                        continue;
                    }

                    if (Matches("%{"))
                    {
                        throw Error("template directives are not supported in moved addresses");
                    }

                    builder.Append('%');
                    _position++;
                    continue;
                }

                if (char.IsHighSurrogate(character))
                {
                    if (_position + 1 >= _text.Length
                        || !char.IsLowSurrogate(_text[_position + 1]))
                    {
                        throw Error("string key contains an unpaired UTF-16 high surrogate");
                    }

                    builder.Append(character);
                    builder.Append(_text[_position + 1]);
                    _position += 2;
                    continue;
                }

                if (char.IsLowSurrogate(character))
                {
                    throw Error("string key contains an unpaired UTF-16 low surrogate");
                }

                builder.Append(character);
                _position++;
            }

            throw Error("unterminated string key");
        }

        private void ReadEscape(StringBuilder builder)
        {
            if (AtEnd)
            {
                throw Error("unterminated escape sequence");
            }

            var escaped = _text[_position++];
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
                case 'u':
                {
                    var codeUnit = ReadHex(4);
                    if (codeUnit is >= 0xD800 and <= 0xDFFF)
                    {
                        throw Error("invalid Unicode escape sequence");
                    }

                    builder.Append((char)codeUnit);
                    break;
                }
                case 'U':
                {
                    var codePoint = ReadHex(8);
                    if (codePoint > 0x10FFFF
                        || codePoint is >= 0xD800 and <= 0xDFFF)
                    {
                        throw Error("invalid Unicode escape sequence");
                    }

                    builder.Append(char.ConvertFromUtf32((int)codePoint));
                    break;
                }
                default:
                    throw Error($"unsupported escape sequence '\\{escaped}'");
            }
        }

        private uint ReadHex(int digits)
        {
            if (_position + digits > _text.Length)
            {
                throw Error("incomplete Unicode escape sequence");
            }

            var hex = _text.AsSpan(_position, digits);
            if (!uint.TryParse(
                    hex,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var value))
            {
                throw Error("invalid Unicode escape sequence");
            }

            _position += digits;
            return value;
        }

        private bool Matches(string value)
        {
            return _position + value.Length <= _text.Length
                && _text.AsSpan(_position, value.Length).SequenceEqual(value);
        }

        private (Rune Rune, int Consumed) DecodeRune()
        {
            var status = Rune.DecodeFromUtf16(
                _text.AsSpan(_position),
                out var rune,
                out var consumed);

            if (status != OperationStatus.Done)
            {
                throw Error("invalid UTF-16 in identifier");
            }

            return (rune, consumed);
        }

        private void SkipLineComment()
        {
            var newline = _text.IndexOf('\n', _position);
            _position = newline < 0 ? _text.Length : newline + 1;
        }
    }
}
