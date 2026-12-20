using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Output;
using Sarsoo.Terraform.Migrator.Core.Planning;
using Sarsoo.Terraform.Migrator.Core.Validation;
using Spectre.Console;

namespace Sarsoo.Terraform.Migrator;

public enum ReviewAction
{
    AcceptProposal,
    ManualPair,
    RejectProposal,
    SkipDelete,
    StopReview,
}

public sealed record ReviewChoice(
    ReviewAction Action,
    MoveProposal? Proposal,
    string Label);

public sealed class SpectreMigratorUi
{
    private static readonly Style MutedStyle = new(foreground: Color.Grey);
    private readonly IAnsiConsole _console;

    public SpectreMigratorUi(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _console = console;
    }

    public void ShowBanner()
    {
        _console.Write(new FigletText("TF Migrator")
            .LeftJustified()
            .Color(Color.Cyan1));
        _console.Write(new Rule("[grey]Terraform moved-block assistant[/]")
            .RuleStyle(Style.Parse("grey")));
    }

    public void ShowContext(
        string workingDirectory,
        string movedFilePath,
        int existingMoveCount,
        string planSource)
    {
        var grid = new Grid()
            .AddColumn(new GridColumn().NoWrap())
            .AddColumn();

        grid.AddRow(
            new Text("Directory", MutedStyle),
            new Text(workingDirectory));
        grid.AddRow(
            new Text("Moved file", MutedStyle),
            new Text(movedFilePath));
        grid.AddRow(
            new Text("Existing moves", MutedStyle),
            new Text(existingMoveCount.ToString()));
        grid.AddRow(
            new Text("Plan source", MutedStyle),
            new Text(planSource));

        _console.Write(new Panel(grid)
            .Header("[bold]Session[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Grey));
    }

    public async Task<T> StatusAsync<T>(string message, Func<Task<T>> action)
    {
        return await _console.Status()
            .Spinner(Spinner.Known.Dots)
            .StartAsync(message, async context =>
            {
                context.Spinner(Spinner.Known.Dots);
                return await action();
            });
    }

    public void ShowPlanSummary(
        MoveCandidateSet candidates,
        IReadOnlyList<MoveProposal> proposals,
        int existingMoveCount,
        IReadOnlyList<PlanExtractionProblem> problems)
    {
        var grid = new Grid()
            .AddColumn(new GridColumn().NoWrap())
            .AddColumn();

        grid.AddRow(new Text("Pure deletes", MutedStyle), new Text(candidates.Deletes.Count.ToString()));
        grid.AddRow(new Text("Pure creates", MutedStyle), new Text(candidates.Creates.Count.ToString()));
        grid.AddRow(new Text("Initial suggestions", MutedStyle), new Text(proposals.Count.ToString()));
        grid.AddRow(new Text("Recorded moves", MutedStyle), new Text(existingMoveCount.ToString()));

        _console.Write(new Panel(grid)
            .Header("[bold]Plan summary[/]")
            .Border(BoxBorder.Rounded));

        if (problems.Count == 0)
        {
            return;
        }

        var table = new Table()
            .Title("[yellow]Addresses that could not be parsed[/]")
            .Border(TableBorder.Rounded);
        table.AddColumn("Role");
        table.AddColumn("Address");
        table.AddColumn("Problem");

        foreach (var problem in problems)
        {
            table.AddRow(
                new Text(problem.Role.ToString()),
                new Text(problem.Address),
                new Text(problem.Message));
        }

        _console.Write(table);
    }

    public ReviewChoice PromptReviewChoice(
        TerraformAddress deleteAddress,
        IReadOnlyList<MoveProposal> proposals,
        int position,
        int total,
        bool hasManualCandidates)
    {
        _console.Write(new Rule($"[bold]Delete {position} of {total}[/]")
            .LeftJustified());

        _console.Write(new Panel(new Text(
                deleteAddress.ToCanonicalString(),
                new Style(foreground: Color.Red)))
            .Header("Planned delete")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Red));

        if (proposals.Count == 0)
        {
            _console.MarkupLine("[yellow]No automatic suggestions for this delete.[/]");
        }
        else
        {
            var table = new Table()
                .Border(TableBorder.Rounded)
                .Expand();
            table.AddColumn(new TableColumn("#").Centered());
            table.AddColumn("Proposed create");
            table.AddColumn("Evidence");
            table.AddColumn("Review");

            for (var index = 0; index < proposals.Count; index++)
            {
                var proposal = proposals[index];
                var requiresProviderCheck =
                    proposal.Evidence.RequiresProviderConfirmation
                    || !string.Equals(
                        proposal.From.Type,
                        proposal.To.Type,
                        StringComparison.Ordinal);

                table.AddRow(
                    new Text((index + 1).ToString()),
                    new Text(proposal.To.ToCanonicalString()),
                    new Text(proposal.Evidence.Description),
                    requiresProviderCheck
                        ? new Text("Provider check", new Style(foreground: Color.Yellow))
                        : new Text("Standard", MutedStyle));
            }

            _console.Write(table);
        }

        var choices = new List<ReviewChoice>();
        for (var index = 0; index < proposals.Count; index++)
        {
            var proposal = proposals[index];
            choices.Add(new ReviewChoice(
                ReviewAction.AcceptProposal,
                proposal,
                $"Accept suggestion #{index + 1}: {Escape(proposal.To.ToCanonicalString())} "
                + $"({proposal.Evidence.Kind})"));
        }

        if (hasManualCandidates)
        {
            choices.Add(new ReviewChoice(
                ReviewAction.ManualPair,
                null,
                "Pair manually with another create address..."));
        }

        if (proposals.Count > 0)
        {
            choices.Add(new ReviewChoice(
                ReviewAction.RejectProposal,
                null,
                "Reject one of the suggestions..."));
        }

        choices.Add(new ReviewChoice(
            ReviewAction.SkipDelete,
            null,
            "Skip this delete (leave unmatched)"));
        choices.Add(new ReviewChoice(
            ReviewAction.StopReview,
            null,
            "Stop reviewing and continue"));

        return _console.Prompt(
            new SelectionPrompt<ReviewChoice>()
                .Title("[bold]Select an action[/]")
                .PageSize(15)
                .AddChoices(choices)
                .UseConverter(choice => choice.Label));
    }

    public TerraformAddress? PromptManualCreate(
        IReadOnlyList<TerraformAddress> candidates)
    {
        var choices = candidates
            .Select(address => new CreateChoice(
                address,
                Escape(address.ToCanonicalString())))
            .Append(new CreateChoice(null, "Back"))
            .ToArray();

        var selected = _console.Prompt(
            new SelectionPrompt<CreateChoice>()
                .Title("[bold]Choose a create address to pair manually[/]")
                .PageSize(15)
                .EnableSearch()
                .AddChoices(choices)
                .UseConverter(choice => choice.Label));

        return selected.Address;
    }

    public MoveProposal? PromptRejectProposal(
        IReadOnlyList<MoveProposal> proposals)
    {
        var choices = proposals
            .Select(proposal => new RejectChoice(
                proposal,
                Escape($"{proposal.To} ({proposal.Evidence.Kind})")))
            .Append(new RejectChoice(null, "Back"))
            .ToArray();

        var selected = _console.Prompt(
            new SelectionPrompt<RejectChoice>()
                .Title("[bold]Reject which suggestion?[/]")
                .PageSize(15)
                .AddChoices(choices)
                .UseConverter(choice => choice.Label));

        return selected.Proposal;
    }

    public bool ConfirmProviderTypeChange(
        TerraformAddress from,
        TerraformAddress to,
        string? description)
    {
        var detail = string.IsNullOrWhiteSpace(description)
            ? "This manual pairing changes the resource type."
            : description;

        var panel = new Panel(
            new Markup(
                $"[yellow]From:[/] {Escape(from.ToCanonicalString())}\n"
                + $"[yellow]To:[/]   {Escape(to.ToCanonicalString())}\n\n"
                + $"{Escape(detail)}\n"
                + "Terraform can only move between resource types when the provider supports it."))
            .Header("[yellow]Provider confirmation required[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Yellow);

        _console.Write(panel);
        return _console.Confirm(
            "[yellow]Confirm that the provider supports this type change?[/]",
            defaultValue: false);
    }

    public void ShowConfirmed(ConfirmedMove move)
    {
        _console.MarkupLine(
            $"[green]Confirmed[/] {Escape(move.From.ToCanonicalString())} "
            + $"[grey]→[/] {Escape(move.To.ToCanonicalString())}");

        if (move.RequiresProviderConfirmation)
        {
            _console.MarkupLine(
                "[yellow]Flagged for provider confirmation in the generated file.[/]");
        }
    }

    public void ShowConfirmationFailure(string message)
    {
        _console.MarkupLine($"[red]Not confirmed:[/] {Escape(message)}");
    }

    public void ShowRejected(MoveProposal proposal)
    {
        _console.MarkupLine(
            $"[grey]Suggestion hidden:[/] {Escape(proposal.From.ToCanonicalString())} "
            + $"[grey]→[/] {Escape(proposal.To.ToCanonicalString())}");
    }

    public void ShowSkipped(TerraformAddress address)
    {
        _console.MarkupLine(
            $"[grey]Skipped:[/] {Escape(address.ToCanonicalString())}");
    }

    public bool ConfirmStopReview(int remainingDeletes)
    {
        var suffix = remainingDeletes == 1 ? "delete" : "deletes";
        return _console.Confirm(
            $"[yellow]Stop reviewing? {remainingDeletes} {suffix} will remain unmatched.[/]",
            defaultValue: false);
    }

    public void ShowNoMovesConfirmed(ProposalSession session)
    {
        _console.Write(new Panel(
            new Text(
                $"No moves confirmed. "
                + $"{session.RemainingDeletes.Count + session.SkippedDeletes.Count} "
                + "delete(s) were left unmatched or skipped and no file was modified."))
            .Header("No changes")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Grey));
    }

    public void ShowConfirmedMovesSummary(
        ProposalSession session,
        IReadOnlyList<ConfirmedMove> newMoves,
        string movedFilePath,
        bool fileExists)
    {
        var table = new Table()
            .Title("[bold]Confirmed moves[/]")
            .Border(TableBorder.Rounded)
            .Expand();
        table.AddColumn("From");
        table.AddColumn("To");
        table.AddColumn("Evidence");
        table.AddColumn("Review");

        foreach (var move in session.ConfirmedMoves
            .OrderBy(move => move.From.ToCanonicalString(), StringComparer.Ordinal)
            .ThenBy(move => move.To.ToCanonicalString(), StringComparer.Ordinal))
        {
            table.AddRow(
                new Text(move.From.ToCanonicalString()),
                new Text(move.To.ToCanonicalString()),
                new Text(move.Evidence?.Kind.ToString() ?? "Manual"),
                move.RequiresProviderConfirmation
                    ? new Text("Provider check", new Style(foreground: Color.Yellow))
                    : new Text("Standard", MutedStyle));
        }

        _console.Write(table);

        var summary = new Grid()
            .AddColumn(new GridColumn().NoWrap())
            .AddColumn();
        summary.AddRow(new Text("Target file", MutedStyle), new Text(movedFilePath));
        summary.AddRow(
            new Text("File action", MutedStyle),
            new Text(fileExists ? "Append to existing file" : "Create new file"));
        summary.AddRow(
            new Text("New moved blocks", MutedStyle),
            new Text(newMoves.Count.ToString()));
        summary.AddRow(
            new Text("Already recorded", MutedStyle),
            new Text((session.ConfirmedMoves.Count - newMoves.Count).ToString()));
        summary.AddRow(
            new Text("Skipped deletes", MutedStyle),
            new Text(session.SkippedDeletes.Count.ToString()));
        summary.AddRow(
            new Text("Unmatched deletes", MutedStyle),
            new Text(session.RemainingDeletes.Count.ToString()));
        summary.AddRow(
            new Text("Unmatched creates", MutedStyle),
            new Text(session.RemainingCreates.Count.ToString()));

        _console.Write(new Panel(summary)
            .Header("[bold]Output summary[/]")
            .Border(BoxBorder.Rounded));

        if (newMoves.Count > 0)
        {
            var preview = MovedBlockFileFormatter.FormatBlocks(newMoves);
            _console.Write(new Panel(new Text(preview.TrimEnd()))
                .Header("[bold]Blocks to add[/]")
                .Border(BoxBorder.Rounded)
                .BorderColor(Color.Green));
        }
    }

    public bool ConfirmWrite(string movedFilePath, int newMoveCount, bool fileExists)
    {
        var question = fileExists
            ? $"[green]Append {newMoveCount} moved block(s) to {Escape(movedFilePath)}?[/]"
            : $"[green]Create {Escape(movedFilePath)} with {newMoveCount} moved block(s)?[/]";

        return _console.Confirm(question, defaultValue: true);
    }

    public void ShowWriteResult(MovedFileWriteResult result, string movedFilePath)
    {
        var message = result.Action switch
        {
            MovedFileWriteAction.Created =>
                $"Created {movedFilePath} with {result.AddedMoves} moved block(s).",
            MovedFileWriteAction.Appended =>
                $"Appended {result.AddedMoves} moved block(s) to {movedFilePath}.",
            _ => $"{movedFilePath} is unchanged; all confirmed moves were already recorded.",
        };

        var color = result.Action == MovedFileWriteAction.Unchanged ? "grey" : "green";
        _console.MarkupLine($"[{color}]{Escape(message)}[/]");
    }

    public void ShowVerificationResults(
        IReadOnlyList<MoveVerificationResult> results,
        bool allVerified)
    {
        var table = new Table()
            .Title("[bold]Verification plan[/]")
            .Border(TableBorder.Rounded)
            .Expand();
        table.AddColumn("From");
        table.AddColumn("To");
        table.AddColumn("Status");
        table.AddColumn("Detail");

        foreach (var result in results)
        {
            table.AddRow(
                new Text(result.Move.From.ToCanonicalString()),
                new Text(result.Move.To.ToCanonicalString()),
                result.Verified
                    ? new Markup("[green]Verified[/]")
                    : new Markup("[red]Failed[/]"),
                new Text(result.Message));
        }

        _console.Write(table);

        if (allVerified)
        {
            _console.Write(new Panel(
                new Markup("[green]All confirmed moves were recognised by Terraform plan.[/]"))
                .Border(BoxBorder.Rounded)
                .BorderColor(Color.Green));
        }
    }

    public void ShowTerraformFailure(string title, TerraformCommandException exception)
    {
        _console.Write(new Panel(new Text(exception.Message))
            .Header($"[red]{Escape(title)}[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Red));

        if (!string.IsNullOrWhiteSpace(exception.StandardError))
        {
            WriteDetailPanel("Error output", exception.StandardError);
        }

        if (!string.IsNullOrWhiteSpace(exception.StandardOutput))
        {
            WriteDetailPanel("Output", exception.StandardOutput);
        }
    }

    public void ShowError(string title, string message)
    {
        _console.Write(new Panel(new Text(message))
            .Header($"[red]{Escape(title)}[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Red));
    }

    public void ShowInfo(string message)
    {
        _console.MarkupLine($"[grey]{Escape(message)}[/]");
    }

    public void ShowWarning(string message)
    {
        _console.MarkupLine($"[yellow]{Escape(message)}[/]");
    }

    public void ShowSuccess(string message)
    {
        _console.MarkupLine($"[green]{Escape(message)}[/]");
    }

    private void WriteDetailPanel(string title, string content)
    {
        var trimmed = content.Trim();
        const int maximumLength = 6000;
        if (trimmed.Length > maximumLength)
        {
            trimmed = trimmed[..maximumLength] + "\n... (truncated)";
        }

        _console.Write(new Panel(new Text(trimmed))
            .Header($"[grey]{Escape(title)}[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Grey));
    }

    private static string Escape(string value)
    {
        return Markup.Escape(value);
    }

    private sealed record CreateChoice(
        TerraformAddress? Address,
        string Label);

    private sealed record RejectChoice(
        MoveProposal? Proposal,
        string Label);
}
