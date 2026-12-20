using System.Text;
using Sarsoo.Terraform.JsonOutput.Plan;
using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Matching;
using Sarsoo.Terraform.Migrator.Core.Output;
using Sarsoo.Terraform.Migrator.Core.Planning;
using Sarsoo.Terraform.Migrator.Core.Terraform;
using Sarsoo.Terraform.Migrator.Core.Validation;
using Spectre.Console;

namespace Sarsoo.Terraform.Migrator;

public sealed record MigratorOptions(
    string WorkingDirectory,
    string MovedFile,
    string TerraformExecutable,
    string? PlanJsonFile,
    bool SkipVerification);

public sealed class MigratorApplication
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private static readonly UTF8Encoding Utf8NoBom = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    private readonly SpectreMigratorUi _ui;

    public MigratorApplication(IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        _ui = new SpectreMigratorUi(console);
    }

    public async Task<int> RunAsync(
        MigratorOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        _ui.ShowBanner();

        try
        {
            return await RunCoreAsync(options, cancellationToken);
        }
        catch (TerraformCommandException exception)
        {
            _ui.ShowTerraformFailure("terraform command failed", exception);
            return 1;
        }
        catch (Exception exception) when (exception is
            IOException
            or UnauthorizedAccessException
            or DecoderFallbackException
            or FormatException
            or InvalidOperationException)
        {
            _ui.ShowError("Terraform migrator failed", exception.Message);
            return 1;
        }
    }

    private async Task<int> RunCoreAsync(
        MigratorOptions options,
        CancellationToken cancellationToken)
    {
        var workingDirectory = Path.GetFullPath(options.WorkingDirectory);
        if (!Directory.Exists(workingDirectory))
        {
            _ui.ShowError(
                "Working directory not found",
                $"'{workingDirectory}' does not exist.");
            return 1;
        }

        var movedFilePath = Path.IsPathRooted(options.MovedFile)
            ? Path.GetFullPath(options.MovedFile)
            : Path.GetFullPath(Path.Combine(workingDirectory, options.MovedFile));

        if (!string.Equals(
                Path.GetExtension(movedFilePath),
                ".tf",
                StringComparison.OrdinalIgnoreCase))
        {
            _ui.ShowError(
                "Invalid moved file",
                $"The moved output must be a .tf file: '{movedFilePath}'.");
            return 1;
        }

        var movedDirectory = Path.GetDirectoryName(movedFilePath);
        if (string.IsNullOrWhiteSpace(movedDirectory)
            || !Directory.Exists(movedDirectory))
        {
            _ui.ShowError(
                "Output directory not found",
                $"The directory for '{movedFilePath}' does not exist.");
            return 1;
        }

        byte[]? originalBytes = null;
        string? existingContent = null;
        IReadOnlyList<ExistingMovedBlock> existingMoves = [];

        if (File.Exists(movedFilePath))
        {
            originalBytes = await File.ReadAllBytesAsync(
                movedFilePath,
                cancellationToken);
            existingContent = await File.ReadAllTextAsync(
                movedFilePath,
                StrictUtf8,
                cancellationToken);

            try
            {
                existingMoves = ExistingMovedBlockReader.Read(existingContent);
            }
            catch (FormatException exception)
            {
                _ui.ShowError(
                    "Existing moved file cannot be inspected",
                    $"{movedFilePath} was left untouched.\n\n{exception.Message}");
                return 1;
            }
        }

        var planSource = options.PlanJsonFile is null
            ? "terraform plan"
            : Path.GetFullPath(options.PlanJsonFile);

        _ui.ShowContext(
            workingDirectory,
            movedFilePath,
            existingMoves.Count,
            planSource);

        var cli = new TerraformCli(options.TerraformExecutable);
        PlanRepresentation plan;
        string? initialOverlayPath = null;

        try
        {
            if (options.PlanJsonFile is not null)
            {
                var planPath = Path.GetFullPath(options.PlanJsonFile);
                if (!File.Exists(planPath))
                {
                    _ui.ShowError(
                        "Plan file not found",
                        $"'{planPath}' does not exist.");
                    return 1;
                }

                var json = await File.ReadAllTextAsync(planPath, cancellationToken);
                plan = TerraformPlanAdapter.Deserialize(json);
            }
            else
            {
                if (existingMoves.Count > 0
                    && !IsLoadedByRootModule(movedFilePath, workingDirectory))
                {
                    // The output file is outside the root module (or hidden), so
                    // Terraform would not see its history. Put the existing file
                    // into the root module temporarily so the initial plan
                    // simulates the moves from earlier runs.
                    initialOverlayPath = Path.Combine(
                        workingDirectory,
                        $"tfm-history-{Guid.NewGuid():N}.tf");
                    await File.WriteAllTextAsync(
                        initialOverlayPath,
                        existingContent!,
                        Utf8NoBom,
                        cancellationToken);
                }

                plan = await _ui.StatusAsync(
                    "Running terraform plan...",
                    () => cli.PlanJsonAsync(workingDirectory, cancellationToken));
            }
        }
        finally
        {
            if (initialOverlayPath is not null && File.Exists(initialOverlayPath))
            {
                File.Delete(initialOverlayPath);
            }
        }

        var snapshot = TerraformPlanAdapter.ToSnapshot(plan);
        var candidates = snapshot.ExtractMoveCandidates();
        var session = new ProposalSession(candidates);

        _ui.ShowPlanSummary(
            candidates,
            session.CurrentProposals,
            existingMoves.Count,
            candidates.Problems);

        if (candidates.Deletes.Count == 0 && candidates.Creates.Count == 0)
        {
            _ui.ShowInfo(
                "No pure deletes or creates were found in this plan. Nothing to review.");
            return 0;
        }

        ReviewMoves(session);

        if (session.ConfirmedMoves.Count == 0)
        {
            _ui.ShowNoMovesConfirmed(session);
            return 0;
        }

        MovedBlockFileAppendResult appendPreview;
        try
        {
            appendPreview = MovedBlockFileAppender.Append(
                existingContent,
                session.ConfirmedMoves);
        }
        catch (Exception exception) when (exception is
            FormatException
            or InvalidOperationException)
        {
            _ui.ShowError(
                "Cannot add moves to the existing file",
                exception.Message);
            return 1;
        }

        _ui.ShowConfirmedMovesSummary(
            session,
            appendPreview.AddedMoves,
            movedFilePath,
            fileExists: existingContent is not null);

        if (appendPreview.AddedMoves.Count == 0)
        {
            _ui.ShowInfo(
                "Every confirmed move is already present in the moved file. "
                + "The file will not be modified.");
        }
        else if (!_ui.ConfirmWrite(
            movedFilePath,
            appendPreview.AddedMoves.Count,
            fileExists: existingContent is not null))
        {
            _ui.ShowInfo("Write cancelled. No files were modified.");
            return 0;
        }

        MovedFileWriteResult writeResult;
        try
        {
            writeResult = MovedBlockFileWriter.Write(
                movedFilePath,
                session.ConfirmedMoves);
        }
        catch (Exception exception) when (exception is
            FormatException
            or InvalidOperationException)
        {
            _ui.ShowError("Cannot write moved file", exception.Message);
            return 1;
        }

        _ui.ShowWriteResult(writeResult, movedFilePath);

        if (options.SkipVerification)
        {
            _ui.ShowWarning(
                "Verification skipped. Review the moved file before applying.");
            return 0;
        }

        return await VerifyAsync(
            workingDirectory,
            movedFilePath,
            originalBytes,
            cli,
            session.ConfirmedMoves,
            cancellationToken);
    }

    private void ReviewMoves(ProposalSession session)
    {
        var totalDeletes = session.RemainingDeletes.Count;
        var processedDeletes = 0;

        while (session.RemainingDeletes.Count > 0)
        {
            var current = session.RemainingDeletes[0];
            var proposals = session.ProposalsFor(current);
            var manualCandidates = session.RemainingCreates
                .Where(create => create.Mode == current.Mode)
                .OrderBy(
                    create => create.ToCanonicalString(),
                    StringComparer.Ordinal)
                .ToArray();

            var choice = _ui.PromptReviewChoice(
                current,
                proposals,
                processedDeletes + 1,
                totalDeletes,
                manualCandidates.Length > 0);

            switch (choice.Action)
            {
                case ReviewAction.AcceptProposal:
                {
                    var proposal = choice.Proposal!;
                    if (!ConfirmProviderIfNeeded(
                        proposal.From,
                        proposal.To,
                        proposal.Evidence))
                    {
                        break;
                    }

                    var result = session.Confirm(proposal);
                    if (!result.Success)
                    {
                        _ui.ShowConfirmationFailure(result.Message);
                        break;
                    }

                    _ui.ShowConfirmed(result.ConfirmedMove!);
                    processedDeletes++;
                    break;
                }
                case ReviewAction.ManualPair:
                {
                    var selected = _ui.PromptManualCreate(manualCandidates);
                    if (selected is null)
                    {
                        break;
                    }

                    if (!ConfirmProviderIfNeeded(current, selected, evidence: null))
                    {
                        break;
                    }

                    var result = session.Confirm(current, selected);
                    if (!result.Success)
                    {
                        _ui.ShowConfirmationFailure(result.Message);
                        break;
                    }

                    _ui.ShowConfirmed(result.ConfirmedMove!);
                    processedDeletes++;
                    break;
                }
                case ReviewAction.RejectProposal:
                {
                    var rejected = _ui.PromptRejectProposal(proposals);
                    if (rejected is not null
                        && session.RejectProposal(rejected.From, rejected.To))
                    {
                        _ui.ShowRejected(rejected);
                    }

                    break;
                }
                case ReviewAction.SkipDelete:
                {
                    if (session.SkipDelete(current))
                    {
                        _ui.ShowSkipped(current);
                        processedDeletes++;
                    }

                    break;
                }
                case ReviewAction.StopReview:
                {
                    if (_ui.ConfirmStopReview(session.RemainingDeletes.Count))
                    {
                        return;
                    }

                    break;
                }
            }
        }
    }

    private bool ConfirmProviderIfNeeded(
        TerraformAddress from,
        TerraformAddress to,
        MoveEvidence? evidence)
    {
        var requiresProviderCheck =
            evidence?.RequiresProviderConfirmation == true
            || !string.Equals(from.Type, to.Type, StringComparison.Ordinal);

        return !requiresProviderCheck
            || _ui.ConfirmProviderTypeChange(from, to, evidence?.Description);
    }

    private async Task<int> VerifyAsync(
        string workingDirectory,
        string movedFilePath,
        byte[]? originalBytes,
        TerraformCli cli,
        IReadOnlyList<ConfirmedMove> confirmedMoves,
        CancellationToken cancellationToken)
    {
        string? overlayPath = null;

        try
        {
            var finalContent = await File.ReadAllTextAsync(
                movedFilePath,
                StrictUtf8,
                cancellationToken);

            if (!IsLoadedByRootModule(movedFilePath, workingDirectory))
            {
                overlayPath = Path.Combine(
                    workingDirectory,
                    $"tfm-verify-{Guid.NewGuid():N}.tf");
                await File.WriteAllTextAsync(
                    overlayPath,
                    finalContent,
                    Utf8NoBom,
                    cancellationToken);
            }

            PlanRepresentation verificationPlan;
            try
            {
                verificationPlan = await _ui.StatusAsync(
                    "Running terraform plan to verify the moves...",
                    () => cli.PlanJsonAsync(workingDirectory, cancellationToken));
            }
            catch (TerraformCommandException exception)
            {
                await RestoreOriginalAsync(
                    movedFilePath,
                    originalBytes,
                    cancellationToken);
                _ui.ShowTerraformFailure(
                    "Verification plan failed; restored the previous moved file",
                    exception);
                return 1;
            }

            PlanSnapshot verificationSnapshot;
            IReadOnlyList<ExistingMovedBlock> history;
            try
            {
                verificationSnapshot = TerraformPlanAdapter.ToSnapshot(verificationPlan);
                history = ExistingMovedBlockReader.Read(finalContent);
            }
            catch (Exception exception) when (exception is
                FormatException
                or InvalidOperationException)
            {
                await RestoreOriginalAsync(
                    movedFilePath,
                    originalBytes,
                    cancellationToken);
                _ui.ShowError(
                    "Verification output could not be inspected; restored the previous moved file",
                    exception.Message);
                return 1;
            }

            var results = MoveVerifier.Verify(
                verificationSnapshot,
                confirmedMoves,
                history);
            var allVerified = results.All(result => result.Verified);

            _ui.ShowVerificationResults(results, allVerified);

            if (!allVerified)
            {
                await RestoreOriginalAsync(
                    movedFilePath,
                    originalBytes,
                    cancellationToken);
                _ui.ShowWarning(
                    "Not every move was confirmed by Terraform plan. "
                    + "The previous moved file state was restored.");
                return 1;
            }

            _ui.ShowSuccess("Moved file written and verified.");
            return 0;
        }
        catch (Exception exception) when (exception is
            IOException
            or UnauthorizedAccessException
            or DecoderFallbackException)
        {
            await RestoreOriginalAsync(
                movedFilePath,
                originalBytes,
                cancellationToken);
            _ui.ShowError(
                "Verification failed; restored the previous moved file",
                exception.Message);
            return 1;
        }
        finally
        {
            if (overlayPath is not null && File.Exists(overlayPath))
            {
                File.Delete(overlayPath);
            }
        }
    }

    private static bool IsLoadedByRootModule(
        string movedFilePath,
        string workingDirectory)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var movedDirectory = Path.GetDirectoryName(Path.GetFullPath(movedFilePath))
            ?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootDirectory = Path.GetFullPath(workingDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fileName = Path.GetFileName(movedFilePath);

        if (fileName.StartsWith('.') || fileName.StartsWith('#'))
        {
            return false;
        }

        return string.Equals(movedDirectory, rootDirectory, comparison)
            && string.Equals(
                Path.GetExtension(movedFilePath),
                ".tf",
                StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RestoreOriginalAsync(
        string movedFilePath,
        byte[]? originalBytes,
        CancellationToken cancellationToken)
    {
        if (originalBytes is null)
        {
            if (File.Exists(movedFilePath))
            {
                File.Delete(movedFilePath);
            }

            return;
        }

        await File.WriteAllBytesAsync(
            movedFilePath,
            originalBytes,
            cancellationToken);
    }
}
