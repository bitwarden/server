using Bit.SeederUtility.Configuration;
using Bit.SeederUtility.Helpers;
using CommandDotNet;

namespace Bit.SeederUtility.Commands;

[Command("provider", Description = "Seed a Managed Service Provider or Business Unit with an admin who can log in, or a Reseller")]
public class ProviderCommand
{
    [DefaultCommand]
    public async Task ExecuteAsync(ProviderArgs args)
    {
        try
        {
            args.Validate();

            using var deps = SeederServiceFactory.Create(new SeederServiceOptions { EnableMangling = args.Mangle, DisableDataProtection = false });

            var result = await deps.CreateProviderRecipe().SeedAsync(args.ToOptions());

            ConsoleOutput.PrintProviderSummary(result);
            ConsoleOutput.PrintMangleMap(deps);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync($"Error: {ex.Message}");
            Environment.Exit(1);
        }
    }
}
