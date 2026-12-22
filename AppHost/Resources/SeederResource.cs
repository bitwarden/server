using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Bit.AppHost.Resources;

/// <summary>
/// A dashboard resource that runs no process of its own; its commands run the Seeder CLI on request.
/// </summary>
internal sealed class SeederResource(string name) : Resource(name);

/// <summary>
/// Adds the <c>seeder</c> resource with commands that seed a preset, an organization or an individual user by
/// running <c>util/SeederUtility</c>, one seed at a time.
/// </summary>
internal static class SeederResourceExtensions
{
    private const string _resourceName = "seeder";

    private const string _seederProject = "util/SeederUtility";

    private const string _defaultPlaceholder = "CLI default";

    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Adds the seeder resource and its seed preset, seed organization and seed individual commands.
        /// </summary>
        /// <returns>The resource builder for the seeder resource.</returns>
        internal IResourceBuilder<SeederResource> ConfigureSeeder()
        {
            var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, ".."));
            var runner = new SeederRunner(repoRoot);
            var presetsByGroup = LoadPresetsByGroup(
                Path.Combine(repoRoot, "util", "Seeder", "Seeds", "fixtures", "presets"));

            var seeder = builder
                .AddResource(new SeederResource(_resourceName))
                .WithInitialState(new CustomResourceSnapshot
                {
                    ResourceType = "Seeder",
                    State = KnownResourceStates.Active,
                    Properties = []
                })
                .ExcludeFromManifest();

            AddPresetCommand(seeder, runner, presetsByGroup);
            AddOrganizationCommand(seeder, runner);
            AddIndividualCommand(seeder, runner);
            return seeder;
        }
    }

    private static void AddPresetCommand(IResourceBuilder<SeederResource> seeder, SeederRunner runner,
        Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> presetsByGroup) =>
        seeder.WithCommand("seed-preset", "Seed preset",
            context => runner.RunAsync(context, PresetArguments(context.Arguments),
                $"Seeded preset {context.Arguments.GetString("preset")}"),
            new CommandOptions
            {
                Description = "Seed one of the Seeder's presets",
                Arguments = PresetInputs(presetsByGroup)
            });

    private static void AddOrganizationCommand(IResourceBuilder<SeederResource> seeder, SeederRunner runner) =>
        seeder.WithCommand("seed-organization", "Seed organization",
            context => runner.RunAsync(context, CliArguments("organization", context.Arguments),
                $"Seeded organization {context.Arguments.GetString("name")}"),
            new CommandOptions
            {
                Description = "Seed an organization with users and optional vault data",
                Arguments = OrganizationInputs()
            });

    private static void AddIndividualCommand(IResourceBuilder<SeederResource> seeder, SeederRunner runner) =>
        seeder.WithCommand("seed-individual", "Seed individual",
            context => runner.RunAsync(context, CliArguments("individual", context.Arguments),
                $"Seeded {context.Arguments.GetString("subscription")} user"),
            new CommandOptions
            {
                Description = "Seed an individual user",
                Arguments = IndividualInputs()
            });

    /// <summary>
    /// Maps each preset folder to its presets, keyed by the <c>&lt;folder&gt;.&lt;file&gt;</c> name the CLI's
    /// <c>--name</c> takes.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> LoadPresetsByGroup(
        string presetsDirectory) =>
        Directory.EnumerateDirectories(presetsDirectory)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToDictionary(
                group => group,
                IReadOnlyList<KeyValuePair<string, string>> (group) => Directory
                    .EnumerateFiles(Path.Combine(presetsDirectory, group), "*.json")
                    .Select(Path.GetFileNameWithoutExtension)
                    .OfType<string>()
                    .Order(StringComparer.Ordinal)
                    .Select(preset => KeyValuePair.Create($"{group}.{preset}", preset))
                    .ToList());

    private static List<InteractionInput> PresetInputs(
        Dictionary<string, IReadOnlyList<KeyValuePair<string, string>>> presetsByGroup) =>
    [
        new()
        {
            Name = "group",
            Label = "Group",
            InputType = InputType.Choice,
            Placeholder = "Select a group",
            Required = true,
            Options = Choices(presetsByGroup.Keys)
        },
        new()
        {
            Name = "preset",
            Label = "Preset",
            InputType = InputType.Choice,
            Placeholder = "Select a preset",
            Required = true,
            DynamicLoading = new InputLoadOptions
            {
                DependsOnInputs = ["group"],
                LoadCallback = context =>
                {
                    var group = context.AllInputs.GetString("group");
                    context.Input.Options = group is not null && presetsByGroup.TryGetValue(group, out var presets)
                        ? presets
                        : [];
                    return Task.CompletedTask;
                }
            }
        },
        MangleInput()
    ];

    private static List<InteractionInput> OrganizationInputs() =>
    [
        new() { Name = "name", Label = "Name", InputType = InputType.Text, Required = true },
        new()
        {
            Name = "domain",
            Label = "Domain",
            InputType = InputType.Text,
            Required = true,
            Description = "Email domain for users; must end with .example"
        },
        new()
        {
            Name = "users",
            Label = "Users",
            InputType = InputType.Number,
            Required = true,
            Description = "The default status mix needs at least 10"
        },
        new() { Name = "ciphers", Label = "Ciphers", InputType = InputType.Number },
        new() { Name = "groups", Label = "Groups", InputType = InputType.Number },
        new() { Name = "collections", Label = "Collections", InputType = InputType.Number },
        new()
        {
            Name = "density",
            Label = "Density",
            InputType = InputType.Choice,
            Placeholder = _defaultPlaceholder,
            Options = Choices(["balanced", "highPerm", "highCollection", "broad", "minimal", "groupHeavy", "sparse"])
        },
        new()
        {
            Name = "plan-type",
            Label = "Plan type",
            InputType = InputType.Choice,
            Placeholder = _defaultPlaceholder,
            Description = "Defaults to enterprise-annually",
            Options = Choices(["free", "teams-monthly", "teams-annually", "enterprise-monthly",
                "enterprise-annually", "teams-starter", "families-annually"])
        },
        new()
        {
            Name = "org-structure",
            Label = "Org structure",
            InputType = InputType.Choice,
            Placeholder = _defaultPlaceholder,
            Options = Choices(["Traditional", "Spotify", "Modern", "Government", "SchoolDistrict", "Healthcare",
                "Startup"])
        },
        new()
        {
            Name = "region",
            Label = "Region",
            InputType = InputType.Choice,
            Placeholder = _defaultPlaceholder,
            Options = Choices(["NorthAmerica", "Europe", "AsiaPacific", "LatinAmerica", "MiddleEast", "Africa",
                "Global"])
        },
        MangleInput()
    ];

    private static List<InteractionInput> IndividualInputs() =>
    [
        new()
        {
            Name = "subscription",
            Label = "Subscription",
            InputType = InputType.Choice,
            Required = true,
            Options = Choices(["free", "premium"])
        },
        new()
        {
            Name = "first-name",
            Label = "First name",
            InputType = InputType.Text,
            Description = "Set both names or neither; neither seeds a random identity"
        },
        new() { Name = "last-name", Label = "Last name", InputType = InputType.Text },
        new() { Name = "email", Label = "Email", InputType = InputType.Text },
        new()
        {
            Name = "vault",
            Label = "Vault",
            InputType = InputType.Boolean,
            Description = "Generate about 75 personal ciphers and folders"
        },
        MangleInput()
    ];

    private static InteractionInput MangleInput() => new()
    {
        Name = "mangle",
        Label = "Mangle",
        InputType = InputType.Boolean,
        Description = "Make IDs and emails unique so a rerun doesn't collide with an earlier seed"
    };

    private static List<KeyValuePair<string, string>> Choices(IEnumerable<string> values) =>
        values.Select(value => KeyValuePair.Create(value, value)).ToList();

    private static List<string> PresetArguments(InteractionInputCollection inputs)
    {
        List<string> arguments = ["preset"];
        AddOption(arguments, "name", inputs.GetString("preset"));
        AddFlag(arguments, "mangle", inputs.GetString("mangle"));
        return arguments;
    }

    /// <summary>
    /// Builds the CLI arguments from inputs named after the CLI's flags, leaving off empty values and unchecked boxes.
    /// </summary>
    private static List<string> CliArguments(string subcommand, InteractionInputCollection inputs)
    {
        List<string> arguments = [subcommand];
        foreach (var input in inputs.ToArray())
        {
            if (input.InputType == InputType.Boolean)
            {
                AddFlag(arguments, input.Name, input.Value);
            }
            else
            {
                AddOption(arguments, input.Name, input.Value);
            }
        }

        return arguments;
    }

    private static void AddOption(List<string> arguments, string flag, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            arguments.Add($"--{flag}");
            arguments.Add(value);
        }
    }

    private static void AddFlag(List<string> arguments, string flag, string? value)
    {
        if (bool.TryParse(value, out var isChecked) && isChecked)
        {
            arguments.Add($"--{flag}");
        }
    }

    /// <summary>
    /// Builds <c>util/SeederUtility</c> and runs it, one seed at a time across all the seeder's commands.
    /// </summary>
    private sealed class SeederRunner(string repoRoot)
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>
        /// Builds the Seeder CLI, runs it, and returns its stdout result rows on success or its error on failure.
        /// </summary>
        internal async Task<ExecuteCommandResult> RunAsync(
            ExecuteCommandContext context, IReadOnlyList<string> seederArguments, string successMessage)
        {
            // Two concurrent runs would race on the same obj/ folder when building the Seeder.
            if (!_gate.Wait(0))
            {
                return CommandResults.Failure("Another seed is running");
            }

            try
            {
                // Building separately keeps compiler warnings out of the stdout the result dialog shows.
                var build = await RunDotnetAsync(context, ["build", _seederProject]);
                if (build.ExitCode != 0)
                {
                    return CommandResults.Failure("Seeder build failed, see the seeder log");
                }

                var seed = await RunDotnetAsync(context,
                    ["run", "--no-build", "--project", _seederProject, "--", .. seederArguments]);
                return seed.ExitCode == 0
                    ? CommandResults.Success(successMessage, seed.Output, CommandResultFormat.Text,
                        displayImmediately: true)
                    : CommandResults.Failure(seed.FailureMessage);
            }
            catch (OperationCanceledException)
            {
                return CommandResults.Canceled();
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Runs <c>dotnet</c> from the repository root, logging every line, and kills the process tree on cancel.
        /// </summary>
        private async Task<DotnetRun> RunDotnetAsync(ExecuteCommandContext context, IReadOnlyList<string> arguments)
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            var logger = context.Logger;
            var output = new StringBuilder();
            string? errorLine = null;
            string? lastStandardErrorLine = null;

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    return;
                }

                logger.LogInformation("{Line}", e.Data);
                output.AppendLine(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    return;
                }

                logger.LogInformation("{Line}", e.Data);
                if (errorLine is null && e.Data.StartsWith("Error:", StringComparison.Ordinal))
                {
                    errorLine = e.Data;
                }

                if (!string.IsNullOrWhiteSpace(e.Data) && !IsStackTraceLine(e.Data))
                {
                    lastStandardErrorLine = e.Data;
                }
            };

            logger.LogInformation("Running dotnet {Arguments}", string.Join(' ', arguments));
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await process.WaitForExitAsync(context.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }

            // CLI parse errors, such as an invalid number, print no "Error:" line.
            var failureMessage = errorLine ?? lastStandardErrorLine ?? $"Exit code {process.ExitCode}, see the seeder log";
            return new DotnetRun(process.ExitCode, output.ToString(), failureMessage);
        }

        /// <summary>
        /// Matches the indented frame and "--- End of ... stack trace ---" lines of a printed exception, which say
        /// nothing about what failed.
        /// </summary>
        private static bool IsStackTraceLine(string line)
        {
            var trimmed = line.TrimStart();
            return trimmed.Length < line.Length
                && (trimmed.StartsWith("at ", StringComparison.Ordinal)
                    || trimmed.StartsWith("--- End of ", StringComparison.Ordinal));
        }
    }

    /// <param name="ExitCode">The process exit code.</param>
    /// <param name="Output">Everything the process wrote to stdout.</param>
    /// <param name="FailureMessage">The message to show when <paramref name="ExitCode"/> is not zero.</param>
    private sealed record DotnetRun(int ExitCode, string Output, string FailureMessage);
}
