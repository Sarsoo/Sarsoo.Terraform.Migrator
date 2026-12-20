using System.Text;
using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;

namespace Sarsoo.Terraform.Migrator.Core.Output;

public sealed record MovedBlockFileAppendResult(
    string Content,
    IReadOnlyList<ConfirmedMove> AddedMoves);

/// <summary>
/// Appends new moves to existing generated content without rewriting prior
/// moved blocks. Exact duplicates are ignored; conflicting endpoints fail.
/// </summary>
public static class MovedBlockFileAppender
{
    public static MovedBlockFileAppendResult Append(
        string? existingContent,
        IEnumerable<ConfirmedMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);

        var existing = existingContent ?? string.Empty;
        var existingIsEmpty = string.IsNullOrWhiteSpace(existing);
        var index = new MoveIndex();

        if (!existingIsEmpty)
        {
            foreach (var existingMove in ExistingMovedBlockReader.Read(existing))
            {
                index.AddExisting(existingMove.From, existingMove.To);
            }
        }

        var added = new List<ConfirmedMove>();
        foreach (var move in MovedBlockFileFormatter.OrderMoves(moves))
        {
            if (index.TryAdd(move))
            {
                added.Add(move);
            }
        }

        if (added.Count == 0)
        {
            return new MovedBlockFileAppendResult(
                existingIsEmpty ? string.Empty : existing,
                []);
        }

        if (existingIsEmpty)
        {
            return new MovedBlockFileAppendResult(
                MovedBlockFileFormatter.Format(added),
                added.ToArray());
        }

        var builder = new StringBuilder(existing.TrimEnd('\r', '\n', ' ', '\t'));
        builder.Append('\n');
        MovedBlockFileFormatter.AppendBlocks(builder, added);

        return new MovedBlockFileAppendResult(builder.ToString(), added.ToArray());
    }

    private sealed class MoveIndex
    {
        private readonly Dictionary<TerraformAddress, TerraformAddress> _fromTo = [];
        private readonly Dictionary<TerraformAddress, TerraformAddress> _toFrom = [];

        public void AddExisting(TerraformAddress from, TerraformAddress to)
        {
            if (_fromTo.TryGetValue(from, out var existingTo))
            {
                if (existingTo.Equals(to))
                {
                    throw new FormatException(
                        $"Existing moved block file contains a duplicate move from '{from}' to '{to}'.");
                }

                throw new FormatException(
                    $"Existing moved block file contains conflicting moves from '{from}' "
                    + $"to '{existingTo}' and '{to}'.");
            }

            if (_toFrom.TryGetValue(to, out var existingFrom))
            {
                throw new FormatException(
                    $"Existing moved block file contains conflicting moves to '{to}' "
                    + $"from '{existingFrom}' and '{from}'.");
            }

            _fromTo.Add(from, to);
            _toFrom.Add(to, from);
        }

        public bool TryAdd(ConfirmedMove move)
        {
            if (_fromTo.TryGetValue(move.From, out var existingTo))
            {
                if (existingTo.Equals(move.To))
                {
                    return false;
                }

                throw new InvalidOperationException(
                    $"Cannot add move from '{move.From}' to '{move.To}': "
                    + $"an existing move already goes from '{move.From}' to '{existingTo}'.");
            }

            if (_toFrom.TryGetValue(move.To, out var existingFrom))
            {
                if (existingFrom.Equals(move.From))
                {
                    return false;
                }

                throw new InvalidOperationException(
                    $"Cannot add move from '{move.From}' to '{move.To}': "
                    + $"an existing move already arrives at '{move.To}' from '{existingFrom}'.");
            }

            _fromTo.Add(move.From, move.To);
            _toFrom.Add(move.To, move.From);
            return true;
        }
    }
}
