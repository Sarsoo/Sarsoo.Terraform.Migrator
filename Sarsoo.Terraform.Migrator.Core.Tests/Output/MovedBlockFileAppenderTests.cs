using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Output;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Output;

public sealed class MovedBlockFileAppenderTests
{
    [Fact]
    public void Append_WithNoExistingContent_ProducesFreshDocument()
    {
        var move = Move("aws_instance.a", "aws_instance.b");

        var result = MovedBlockFileAppender.Append(null, [move]);

        Assert.Equal([move], result.AddedMoves);
        Assert.Equal(MovedBlockFileFormatter.Format([move]), result.Content);
    }

    [Fact]
    public void Append_PreservesExistingContentAndDoesNotRepeatHeader()
    {
        var existing = MovedBlockFileFormatter.Format(
            [Move("aws_instance.a", "aws_instance.b")]);
        var second = Move("aws_instance.c", "aws_instance.d");

        var result = MovedBlockFileAppender.Append(existing, [second]);

        var expected = existing +
            "\n" +
            "moved {\n" +
            "  from = aws_instance.c\n" +
            "  to   = aws_instance.d\n" +
            "}\n";

        Assert.Equal([second], result.AddedMoves);
        Assert.Equal(expected, result.Content);
    }

    [Fact]
    public void Append_SkipsExactExistingPair()
    {
        var move = Move("aws_instance.a", "aws_instance.b");
        var existing = MovedBlockFileFormatter.Format([move]);

        var result = MovedBlockFileAppender.Append(existing, [move]);

        Assert.Empty(result.AddedMoves);
        Assert.Equal(existing, result.Content);
    }

    [Fact]
    public void Append_SkipsDuplicatePairsWithinNewMoves()
    {
        var first = Move("aws_instance.a", "aws_instance.b");
        var second = Move("aws_instance.c", "aws_instance.d");

        var result = MovedBlockFileAppender.Append(null, [first, second, first]);

        Assert.Equal([first, second], result.AddedMoves);
        Assert.Equal(MovedBlockFileFormatter.Format([first, second]), result.Content);
    }

    [Fact]
    public void Append_AllowsChainFromExistingDestination()
    {
        var existing = MovedBlockFileFormatter.Format(
            [Move("aws_instance.a", "aws_instance.b")]);
        var next = Move("aws_instance.b", "aws_instance.c");

        var result = MovedBlockFileAppender.Append(existing, [next]);

        Assert.Equal([next], result.AddedMoves);
        var expected = existing +
            "\n" +
            "moved {\n" +
            "  from = aws_instance.b\n" +
            "  to   = aws_instance.c\n" +
            "}\n";
        Assert.Equal(expected, result.Content);
    }

    [Fact]
    public void Append_RejectsConflictingFromEndpoint()
    {
        var existing = MovedBlockFileFormatter.Format(
            [Move("aws_instance.a", "aws_instance.b")]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => MovedBlockFileAppender.Append(
                existing,
                [Move("aws_instance.a", "aws_instance.c")]));

        Assert.Contains(
            "already goes from 'aws_instance.a' to 'aws_instance.b'",
            exception.Message);
    }

    [Fact]
    public void Append_RejectsConflictingToEndpoint()
    {
        var existing = MovedBlockFileFormatter.Format(
            [Move("aws_instance.a", "aws_instance.b")]);

        var exception = Assert.Throws<InvalidOperationException>(
            () => MovedBlockFileAppender.Append(
                existing,
                [Move("aws_instance.c", "aws_instance.b")]));

        Assert.Contains(
            "already arrives at 'aws_instance.b' from 'aws_instance.a'",
            exception.Message);
    }

    [Fact]
    public void Append_PreservesManuallyFormattedBlocksAndComments()
    {
        var existing =
            "# keep this comment\n" +
            "moved {\n" +
            "    to = aws_instance.b // old note\n" +
            "    from = aws_instance.a\n" +
            "}\n" +
            "\n" +
            "/* trailing comment */";
        var move = Move("aws_instance.c", "aws_instance.d");

        var result = MovedBlockFileAppender.Append(existing, [move]);

        var expected = existing + "\n" +
            "\n" +
            "moved {\n" +
            "  from = aws_instance.c\n" +
            "  to   = aws_instance.d\n" +
            "}\n";
        Assert.Equal([move], result.AddedMoves);
        Assert.Equal(expected, result.Content);
    }

    [Fact]
    public void Append_RoundTripsHclEscapedKeysWhenCheckingDuplicates()
    {
        var move = new ConfirmedMove(
            new TerraformAddress(
                [new ModuleStep("app", InstanceKey.String("cost${env}"))],
                ResourceMode.Managed,
                "aws_instance",
                "web",
                InstanceKey.String("a\"b\\c\nd\te\b\ff%{x}")),
            Parse("data.aws_ami.ubuntu[0]"),
            Evidence: null,
            RequiresProviderConfirmation: false);
        var existing = MovedBlockFileFormatter.Format([move]);

        var result = MovedBlockFileAppender.Append(existing, [move]);

        Assert.Empty(result.AddedMoves);
        Assert.Equal(existing, result.Content);
    }

    [Fact]
    public void Append_AddsWarningCommentForNewTypeChange()
    {
        var existing = MovedBlockFileFormatter.Format(
            [Move("aws_instance.a", "aws_instance.b")]);
        var typeChange = new ConfirmedMove(
            Parse("aws_instance.web"),
            Parse("aws_spot_instance_request.web"),
            Evidence: null,
            RequiresProviderConfirmation: true);

        var result = MovedBlockFileAppender.Append(existing, [typeChange]);

        Assert.Contains(
            "# Warning: resource type changed from 'aws_instance' to 'aws_spot_instance_request'.\n",
            result.Content);
    }

    [Fact]
    public void Append_RejectsUnsupportedExistingTopLevelConstruct()
    {
        var existing = """
            resource "aws_instance" "web" {}
            """;

        var exception = Assert.Throws<FormatException>(
            () => MovedBlockFileAppender.Append(existing, [Move("aws_instance.a", "aws_instance.b")]));

        Assert.Contains("unsupported top-level construct 'resource'", exception.Message);
    }

    [Fact]
    public void Append_RejectsUnsupportedAttributeInExistingMovedBlock()
    {
        var existing =
            "moved {\n" +
            "  from = aws_instance.a\n" +
            "  to   = aws_instance.b\n" +
            "  provider = aws.other\n" +
            "}\n";

        var exception = Assert.Throws<FormatException>(
            () => MovedBlockFileAppender.Append(existing, [Move("aws_instance.c", "aws_instance.d")]));

        Assert.Contains("unsupported attribute 'provider'", exception.Message);
    }

    [Fact]
    public void Append_RejectsConflictingExistingMovedBlocks()
    {
        var existing =
            "moved {\n" +
            "  from = aws_instance.a\n" +
            "  to   = aws_instance.b\n" +
            "}\n" +
            "\n" +
            "moved {\n" +
            "  from = aws_instance.a\n" +
            "  to   = aws_instance.c\n" +
            "}\n";

        var exception = Assert.Throws<FormatException>(
            () => MovedBlockFileAppender.Append(existing, [Move("aws_instance.d", "aws_instance.e")]));

        Assert.Contains("conflicting moves from 'aws_instance.a'", exception.Message);
    }

    [Fact]
    public void Append_WithNoNewMovesLeavesExistingContentUntouched()
    {
        const string existing = "# comment only\n\n";

        var result = MovedBlockFileAppender.Append(existing, []);

        Assert.Empty(result.AddedMoves);
        Assert.Equal(existing, result.Content);
    }

    private static ConfirmedMove Move(string from, string to)
    {
        return new ConfirmedMove(
            Parse(from),
            Parse(to),
            Evidence: null,
            RequiresProviderConfirmation: false);
    }

    private static TerraformAddress Parse(string text)
    {
        return TerraformAddressParser.Parse(text);
    }
}
