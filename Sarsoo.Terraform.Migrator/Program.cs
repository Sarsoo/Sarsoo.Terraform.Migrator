using System.CommandLine;
using Spectre.Console;

namespace Sarsoo.Terraform.Migrator;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var directoryArgument = new Argument<DirectoryInfo>("directory")
        {
            Description = "Terraform configuration directory to plan (defaults to the current directory).",
            DefaultValueFactory = _ => new DirectoryInfo(Directory.GetCurrentDirectory()),
        };

        var movedFileOption = new Option<string>("--moved-file", "-o")
        {
            Description = "Output .tf file to create or append to. Relative paths are resolved against the Terraform directory (default: moved.tf).",
            DefaultValueFactory = _ => "moved.tf",
        };

        var terraformOption = new Option<string>("--terraform")
        {
            Description = "Terraform executable to run (default: terraform).",
            DefaultValueFactory = _ => "terraform",
        };

        var planFileOption = new Option<string?>("--plan-file")
        {
            Description = "Use recorded `terraform show -json` output instead of running an initial plan.",
        };

        var skipVerifyOption = new Option<bool>("--skip-verify")
        {
            Description = "Do not rerun terraform plan after writing the moved file.",
        };

        var rootCommand = new RootCommand(
            "Find likely Terraform delete/create address moves, confirm them interactively, and write moved blocks.");
        rootCommand.Arguments.Add(directoryArgument);
        rootCommand.Options.Add(movedFileOption);
        rootCommand.Options.Add(terraformOption);
        rootCommand.Options.Add(planFileOption);
        rootCommand.Options.Add(skipVerifyOption);

        rootCommand.SetAction(async (parseResult, cancellationToken) =>
        {
            var directory = parseResult.GetValue(directoryArgument)
                ?? new DirectoryInfo(Directory.GetCurrentDirectory());
            var movedFile = parseResult.GetValue(movedFileOption) ?? "moved.tf";
            var terraform = parseResult.GetValue(terraformOption) ?? "terraform";
            var planFile = parseResult.GetValue(planFileOption);
            var skipVerify = parseResult.GetValue(skipVerifyOption);

            var options = new MigratorOptions(
                directory.FullName,
                movedFile,
                terraform,
                planFile,
                skipVerify);

            var application = new MigratorApplication(AnsiConsole.Console);
            return await application.RunAsync(options, cancellationToken);
        });

        return await rootCommand.Parse(args).InvokeAsync();
    }
}
