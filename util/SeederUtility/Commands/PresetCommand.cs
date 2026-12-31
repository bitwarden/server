using System.Text.Json;
using Bit.Seeder.Models;
using Bit.Seeder.Recipes;
using Bit.Seeder.Services;
using Bit.SeederUtility.Configuration;
using Bit.SeederUtility.Helpers;
using CommandDotNet;

namespace Bit.SeederUtility.Commands;

[Command("preset", Description = "Seed database using a named preset")]
public class PresetCommand
{
    [DefaultCommand]
    public async Task ExecuteAsync(PresetArgs args)
    {
        try
        {
            args.Validate();

            if (args.List)
            {
                PrintAvailablePresets(args.GetOutputFormat());
                return;
            }

            var kind = PresetCatalogService.GetKind(args.Name!);
            args.ValidateFor(kind);

            await (kind switch
            {
                PresetKind.Organization => RunOrganizationPresetAsync(args),
                PresetKind.Individual => RunIndividualPresetAsync(args),
                PresetKind.Provider => RunProviderPresetAsync(args)
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync($"Error: {ex.Message}");
            Environment.Exit(1);
        }
    }

    private static async Task RunOrganizationPresetAsync(PresetArgs args)
    {
        using var deps = SeederServiceFactory.Create(new SeederServiceOptions { EnableMangling = args.Mangle, DisableDataProtection = args.NoDataProtection });

        await Console.Error.WriteLineAsync($"Seeding organization from preset '{args.Name}'...");
        var result = await ConsoleProgressReporter.RunWithProgressAsync(
            deps.ToDependencies(),
            d => new OrganizationRecipe(d).SeedAsync(
                args.Name!,
                args.Password,
                args.KdfIterations,
                args.OrgName,
                args.OwnerEmail,
                stripeBilling: args.ToStripeBillingOptions()));

        if (args.GetOutputFormat() == OutputFormat.Json)
        {
            ConsoleOutput.PrintCredentialsJson(result.Credentials);
        }
        else
        {
            PrintOrganizationSummary(result, args.StripeBilling);
        }

        ConsoleOutput.PrintMangleMap(deps);

        if (result.SsoIdentifier is not null)
        {
            ConsoleOutput.PrintSsoWiring(result.OrganizationId, result.SsoIdentifier, result.OwnerEmail);
        }
    }

    private static void PrintOrganizationSummary(OrganizationSeedResult result, bool stripeBillingRequested)
    {
        ConsoleOutput.PrintRow("Organization", result.OrganizationId);
        if (result.OwnerEmail is not null)
        {
            ConsoleOutput.PrintRow("Owner", result.OwnerEmail);
        }
        ConsoleOutput.PrintRow("Password", result.Password);
        if (result.ApiKey is not null)
        {
            ConsoleOutput.PrintRow("ApiKey", result.ApiKey);
        }
        ConsoleOutput.PrintCountRow("Users", result.UsersCount);
        ConsoleOutput.PrintCountRow("Groups", result.GroupsCount);
        ConsoleOutput.PrintCountRow("Collections", result.CollectionsCount);
        ConsoleOutput.PrintCountRow("Ciphers", result.CiphersCount);
        ConsoleOutput.PrintCountRow("Projects", result.ProjectsCount);
        ConsoleOutput.PrintCountRow("Secrets", result.SecretsCount);
        ConsoleOutput.PrintCountRow("MachineAccounts", result.MachineAccountsCount);

        foreach (var accessToken in result.Credentials.AccessTokens)
        {
            ConsoleOutput.PrintRow("AccessToken", $"{accessToken.Token} ({accessToken.MachineAccount}, {accessToken.Name})");
        }

        if (stripeBillingRequested)
        {
            ConsoleOutput.PrintRow("StripeCustomer", result.GatewayCustomerId);
            ConsoleOutput.PrintRow("StripeSubscription", result.GatewaySubscriptionId);
        }
    }

    private static async Task RunIndividualPresetAsync(PresetArgs args)
    {
        using var deps = SeederServiceFactory.Create(new SeederServiceOptions { EnableMangling = args.Mangle, DisableDataProtection = args.NoDataProtection });

        await Console.Error.WriteLineAsync($"Seeding individual user from preset '{args.Name}'...");
        var result = await ConsoleProgressReporter.RunWithProgressAsync(
            deps.ToDependencies(),
            d => new IndividualUserRecipe(d).SeedAsync(args.Name!, args.Password, args.KdfIterations));

        if (args.GetOutputFormat() == OutputFormat.Json)
        {
            ConsoleOutput.PrintCredentialsJson(result.Credentials);
        }
        else
        {
            PrintUserSummary(result);
        }

        ConsoleOutput.PrintMangleMap(deps);
    }

    private static void PrintUserSummary(UserSeedResult result)
    {
        ConsoleOutput.PrintRow("User", result.UserId);
        if (result.Email is not null)
        {
            ConsoleOutput.PrintRow("Email", result.Email);
        }
        ConsoleOutput.PrintRow("Password", result.Password);
        ConsoleOutput.PrintRow("Premium", result.Premium);
        if (result.ApiKey is not null)
        {
            ConsoleOutput.PrintRow("ApiKey", result.ApiKey);
        }
        ConsoleOutput.PrintCountRow("Folders", result.FoldersCount);
        ConsoleOutput.PrintCountRow("Ciphers", result.CiphersCount);
    }

    private static async Task RunProviderPresetAsync(PresetArgs args)
    {
        using var deps = SeederServiceFactory.Create(new SeederServiceOptions { EnableMangling = args.Mangle, DisableDataProtection = false });

        await Console.Error.WriteLineAsync($"Seeding provider from preset '{args.Name}'...");
        var result = await deps.CreateProviderRecipe().SeedAsync(
            args.Name!, args.Password, args.KdfIterations, args.OrgName, args.OwnerEmail);

        if (args.GetOutputFormat() == OutputFormat.Json)
        {
            ConsoleOutput.PrintCredentialsJson(result.Credentials);
        }
        else
        {
            ConsoleOutput.PrintProviderSummary(result);
        }

        ConsoleOutput.PrintMangleMap(deps);
    }

    private static void PrintAvailablePresets(OutputFormat format = OutputFormat.Text)
    {
        var available = PresetCatalogService.ListAvailable();
        var presetsByKind = available.Presets.ToLookup(PresetCatalogService.GetKind);

        if (format == OutputFormat.Json)
        {
            var output = new
            {
                organization = presetsByKind[PresetKind.Organization],
                individual = presetsByKind[PresetKind.Individual],
                provider = presetsByKind[PresetKind.Provider]
            };
            Console.WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        Console.WriteLine("Organization Presets:");
        foreach (var preset in presetsByKind[PresetKind.Organization])
        {
            Console.WriteLine($"  - {preset}");
        }
        Console.WriteLine();

        Console.WriteLine("Individual User Presets:");
        foreach (var preset in presetsByKind[PresetKind.Individual])
        {
            Console.WriteLine($"  - {preset}");
        }
        Console.WriteLine();

        Console.WriteLine("Provider Presets:");
        foreach (var preset in presetsByKind[PresetKind.Provider])
        {
            Console.WriteLine($"  - {preset}");
        }
        Console.WriteLine();

        Console.WriteLine("Available Fixtures:");
        foreach (var (category, fixtures) in available.Fixtures.OrderBy(kvp => kvp.Key))
        {
            // Guard: Skip empty or single-character categories to prevent IndexOutOfRangeException
            if (string.IsNullOrEmpty(category) || category.Length < 2)
            {
                continue;
            }

            var categoryName = char.ToUpperInvariant(category[0]) + category[1..];
            Console.WriteLine($"  {categoryName}:");
            foreach (var fixture in fixtures)
            {
                Console.WriteLine($"    - {fixture}");
            }
        }

        Console.WriteLine();
        Console.WriteLine("Use: SeederUtility preset --name <name>");
    }
}
