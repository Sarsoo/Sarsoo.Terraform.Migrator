using Sarsoo.Terraform.Command;
using Sarsoo.Terraform.JsonOutput.Plan;
using Sarsoo.Terraform.Migrator.Core.Terraform;
using Sarsoo.Terraform.Plan;

namespace Sarsoo.Terraform.Migrator;

public sealed class TerraformCommandException : Exception
{
    public TerraformCommandException(
        string command,
        int exitCode,
        string standardOutput,
        string standardError,
        Exception? innerException = null)
        : base(BuildMessage(command, exitCode, standardError), innerException)
    {
        Command = command;
        ExitCode = exitCode;
        StandardOutput = standardOutput;
        StandardError = standardError;
    }

    public string Command { get; }

    public int ExitCode { get; }

    public string StandardOutput { get; }

    public string StandardError { get; }

    private static string BuildMessage(
        string command,
        int exitCode,
        string standardError)
    {
        var detail = string.IsNullOrWhiteSpace(standardError)
            ? "no error output"
            : standardError.Trim();

        return $"'{command}' exited with code {exitCode}: {detail}";
    }
}

public sealed class TerraformCli
{
    private readonly string _executable;
    private readonly string _resolvedExecutable;

    public TerraformCli(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        _executable = executable;
        _resolvedExecutable = ResolveExecutable(executable);
    }

    public async Task<PlanRepresentation> PlanJsonAsync(
        string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var planFile = Path.Combine(
            Path.GetTempPath(),
            $"tfm-plan-{Guid.NewGuid():N}.tfplan");

        try
        {
            var generator = new PlanGenerator(
                workingDirectory,
                planFileName: planFile,
                outputFormat: OutputFormat.Parsed,
                tfExecutable: _resolvedExecutable);

            string json;
            try
            {
                json = await generator.Run(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new TerraformCommandException(
                    $"{_executable} plan",
                    -1,
                    string.Empty,
                    exception.Message,
                    exception);
            }

            var errorMessages = await ReadErrorMessagesAsync(
                generator.Output,
                cancellationToken);

            if (generator.Errored)
            {
                var detail = errorMessages.Count > 0
                    ? string.Join(Environment.NewLine, errorMessages)
                    : $"Terraform plan exited with code {generator.ExitCode}.";

                throw new TerraformCommandException(
                    $"{_executable} plan",
                    generator.ExitCode,
                    string.Empty,
                    detail);
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                throw new TerraformCommandException(
                    $"{_executable} show -json",
                    -1,
                    string.Empty,
                    "Terraform produced no plan JSON.");
            }

            return TerraformPlanAdapter.Deserialize(json);
        }
        finally
        {
            if (File.Exists(planFile))
            {
                File.Delete(planFile);
            }
        }
    }

    private static async Task<IReadOnlyList<string>> ReadErrorMessagesAsync(
        System.Threading.Channels.ChannelReader<Sarsoo.Terraform.MachineReadableUI.TerraformMessage>? output,
        CancellationToken cancellationToken)
    {
        if (output is null)
        {
            return [];
        }

        var messages = new List<string>();
        await foreach (var message in output.ReadAllAsync(cancellationToken))
        {
            if (string.Equals(message.Level, "error", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(message.Message))
            {
                messages.Add(message.Message);
            }
        }

        return messages;
    }

    private static string ResolveExecutable(string executable)
    {
        if (File.Exists(executable))
        {
            return Path.GetFullPath(executable);
        }

        if (executable.IndexOfAny(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
        {
            throw new TerraformCommandException(
                executable,
                -1,
                string.Empty,
                $"Terraform executable not found: '{executable}'.");
        }

        var extensions = OperatingSystem.IsWindows()
            ? new[] { string.Empty, ".exe", ".cmd", ".bat" }
            : [string.Empty];
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        foreach (var directory in path.Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var extension in extensions)
            {
                var candidate = Path.Combine(directory, executable + extension);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        throw new TerraformCommandException(
            executable,
            -1,
            string.Empty,
            $"Could not find Terraform executable '{executable}' on PATH.");
    }
}
