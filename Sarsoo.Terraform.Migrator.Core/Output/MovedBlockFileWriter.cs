using System.Text;
using Sarsoo.Terraform.Migrator.Core.Matching;

namespace Sarsoo.Terraform.Migrator.Core.Output;

public enum MovedFileWriteAction
{
    Unchanged,
    Created,
    Appended,
}

public sealed record MovedFileWriteResult(
    MovedFileWriteAction Action,
    int AddedMoves);

public static class MovedBlockFileWriter
{
    private static readonly UTF8Encoding Utf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public static MovedFileWriteResult Write(
        string path,
        IEnumerable<ConfirmedMove> moves)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(moves);

        var moveList = moves.ToArray();

        if (!File.Exists(path))
        {
            var created = MovedBlockFileAppender.Append(null, moveList);
            if (created.AddedMoves.Count == 0)
            {
                return new MovedFileWriteResult(MovedFileWriteAction.Unchanged, 0);
            }

            File.WriteAllText(path, created.Content, Utf8);
            return new MovedFileWriteResult(
                MovedFileWriteAction.Created,
                created.AddedMoves.Count);
        }

        var existing = File.ReadAllText(path, Utf8);
        var appended = MovedBlockFileAppender.Append(existing, moveList);
        if (appended.AddedMoves.Count == 0)
        {
            return new MovedFileWriteResult(MovedFileWriteAction.Unchanged, 0);
        }

        File.WriteAllText(path, appended.Content, Utf8);
        return new MovedFileWriteResult(
            MovedFileWriteAction.Appended,
            appended.AddedMoves.Count);
    }
}
