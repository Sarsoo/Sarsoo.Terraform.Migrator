# Terraform Migrator (`tfm`)

> [!WARNING]
> This tool was a vibe-coded oneshot to help handle large terraform refactors by helping the user generate `moved` blocks
> The library it relies on for terraform orchestration, `Sarsoo.Terraform` was hand-written

Interactive console tool that helps migrate Terraform resource addresses without destroying and recreating resources.

It reads a Terraform plan, finds likely old-to-new pairs among pure deletes and adds, asks you to confirm each pair, writes formatted `moved` blocks to a `.tf` file, and verifies the result with another Terraform plan.

Nothing is accepted automatically. The tool suggests; you decide.

## Features

- Detects likely moves using structural Terraform address evidence only.
- Supports inferred proposals and manual pairing.
- Presents every competing candidate rather than choosing one.
- Confirms pairs one by one with a [Spectre.Console](https://spectreconsole.net/) interface.
- Lets you reject individual suggestions, skip genuinely unmatched deletes, or stop reviewing early.
- Flags resource-type changes and requires explicit provider-support confirmation.
- Creates a moved file or appends to an existing one while preserving move history.
- Supports chained migrations across multiple runs.
- Skips duplicate blocks and rejects conflicting endpoints.
- Reruns `terraform plan` to verify written moves through `previous_address`.
- Restores the previous moved-file state if verification fails.
- Never runs `terraform apply`.

## Requirements

- .NET 10 SDK
- Terraform CLI (1.1 or later for `moved` blocks)
- A Terraform configuration directory that has been initialized for its current configuration, including any renamed module calls
- An interactive terminal for the review prompts

## Build and run

```bash
dotnet build tfm.slnx
dotnet run --project Sarsoo.Terraform.Migrator -- <terraform-directory> [options]
```

For example:

```bash
dotnet run --project Sarsoo.Terraform.Migrator -- ./infra
```

To output to a specific file:

```bash
dotnet run --project Sarsoo.Terraform.Migrator -- ./infra --moved-file moved.tf
```

## Options

| Option                      | Description                                                                                                                 |
| --------------------------- | --------------------------------------------------------------------------------------------------------------------------- |
| `<directory>`               | Terraform configuration directory to plan. Defaults to the current directory.                                               |
| `-o`, `--moved-file <path>` | Output `.tf` file to create or append to. Relative paths are resolved against the Terraform directory. Default: `moved.tf`. |
| `--terraform <path>`        | Terraform executable to run. Default: `terraform`, resolved from `PATH`.                                                    |
| `--plan-file <path>`        | Use recorded `terraform show -json` output instead of running an initial plan.                                              |
| `--skip-verify`             | Write the moved file without running a verification plan.                                                                   |
| `-?`, `-h`, `--help`        | Show help.                                                                                                                  |
| `--version`                 | Show version information.                                                                                                   |

## Expected workflow

1. Refactor the Terraform configuration so it uses the new addresses while state still holds the old addresses.
2. Run `tfm` against the Terraform directory.
3. Review each planned delete and its suggested destinations.
4. Accept a proposal, pair manually, reject a suggestion, skip the delete, or stop reviewing.
5. Confirm the file write.
6. The tool reruns `terraform plan` and checks that each new address has the expected `previous_address`.
7. Apply the resulting Terraform changes yourself after reviewing the output.

Example session flow:

```text
Plan summary
  Pure deletes         1
  Pure creates         1
  Initial suggestions  1
  Recorded moves       0

Delete 1 of 1
  Planned delete: terraform_data.old

  1  Proposed create: terraform_data.new
     Evidence: resource name changed within the same module instance

Select an action:
> Accept suggestion #1
  Pair manually with another create address...
  Reject one of the suggestions...
  Skip this delete (leave unmatched)
  Stop reviewing and continue
```

After confirmation, the tool previews the blocks to add and asks before creating or appending to the moved file.

## How matching works

Only pure `delete` and pure `create` changes are candidates. Updates, no-ops, reads, and replacements are excluded.

The matcher uses Terraform addresses only, including full module paths, resource types/names, resource modes, and instance keys. It does not use tags, remote IDs, attributes, or fuzzy name similarity.

### Same module path

| Difference         | Evidence                                                                    |
| ------------------ | --------------------------------------------------------------------------- |
| Resource name only | `ResourceRenamed`                                                           |
| Instance key only  | `InstanceKeyChanged`                                                        |
| Resource type only | `ResourceTypeChanged` — requires provider support and explicit confirmation |

Other combined changes in the same module are not proposed automatically.

### Different module path

| What matches                                                                     | Evidence              |
| -------------------------------------------------------------------------------- | --------------------- |
| Type, resource name, and key; module length/keys match with a module name change | `ModuleRenamed`       |
| Type, resource name, and key; other module path relocation                       | `ModuleRelocated`     |
| Type and key, with both module path and resource name changed                    | `RenamedAndRelocated` |

The engine generates all qualifying delete/create pairs, ordered by evidence type and canonical address. Confirmed endpoints are reserved immediately, so competing proposals disappear after a pair is accepted.

Managed resources cannot be moved to or from data sources. Manual pairing is allowed without structural evidence as long as both endpoints are unused pure delete/create addresses in the same resource mode.

## Incremental runs and move chains

The moved file is additive history. Existing blocks are preserved and new blocks are appended. For example:

```hcl
moved {
  from = terraform_data.old
  to   = terraform_data.new
}

moved {
  from = terraform_data.new
  to   = terraform_data.final
}
```

On a later run, an existing move such as `old → new` is simulated by Terraform. If the configuration has since changed `new` to `final`, Terraform reports a delete at `new` with `previous_address = old`; the tool proposes `new → final` and appends it as the next link.

If the moved file is outside the Terraform root module or hidden from Terraform, the tool temporarily places its history in a root-level `.tf` file for both the initial plan and verification, so earlier moves are still simulated.

Existing moved files may contain `moved` blocks, comments, and whitespace. Unsupported HCL constructs or malformed content cause the tool to refuse changes rather than risk corrupting history.

## Output format

The generated file is UTF-8 without BOM, uses LF line endings, and follows `terraform fmt` layout. Each confirmed pair becomes one concrete root-level `moved` block:

```hcl
# Generated by Sarsoo Terraform Migrator from a Terraform plan.
# Review these moves before committing or applying.

moved {
  from = module.old["blue"].aws_instance.web["a.b"]
  to   = module.new["blue"].aws_instance.new["a.b"]
}
```

Resource-type changes include a warning comment:

```hcl
# Warning: resource type changed from 'aws_instance' to 'aws_spot_instance_request'.
# Confirm provider support before applying this move.
moved {
  from = aws_instance.web
  to   = aws_spot_instance_request.web
}
```

The header is emitted only when creating a new file. Exact duplicate blocks are skipped; conflicting `from` or `to` endpoints fail before writing. HCL string keys are escaped correctly, including `$${` and `%%{` template escapes.

## Verification

Unless `--skip-verify` is supplied, the tool reruns `terraform plan` with the updated moved file present in the root module and checks that each newly confirmed destination appears with a matching `previous_address`, including earlier addresses in an existing chain.

Updates and replacements at the destination are allowed after a move. A verification failure restores the previous moved-file state — removing a newly created file or restoring the prior contents.

## Current limitations

- Emits exact confirmed instance addresses only; broad/wildcard or module-level move simplification is not implemented.
- Only root-level moved files are generated.
- Managed/data-source moves are not supported.
- Confirmation is always interactive; there is no auto-accept or non-interactive mode.
- The tool does not run `terraform init` or `terraform apply`.
- `--skip-verify` disables verification and rollback.

## Project layout

- `Sarsoo.Terraform.Migrator` — Spectre.Console CLI, Terraform command integration, orchestration, and verification flow.
- `Sarsoo.Terraform.Migrator.Core` — address parsing, plan snapshot extraction, proposal matching, confirmation session state, moved-file formatting/appending, plan adapter, and move verification.
- `Sarsoo.Terraform.Migrator.Core.Tests` — xUnit tests and recorded Terraform plan JSON fixtures.

The plan adapter uses `Sarsoo.Terraform` `0.0.4` (`PlanGenerator` and `JsonOutputContext`).

## Development

Run all tests:

```bash
dotnet test tfm.slnx
```

Build the solution:

```bash
dotnet build tfm.slnx
```
