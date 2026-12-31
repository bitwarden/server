using Bit.Core.AdminConsole.Enums.Provider;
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

            ConsoleOutput.PrintRow("Provider", result.ProviderId);
            foreach (var member in result.Members)
            {
                var label = member.Type switch
                {
                    ProviderUserType.ProviderAdmin => "Admin",
                    ProviderUserType.ServiceUser => "Service user"
                };
                ConsoleOutput.PrintRow(label, member.Email);
            }

            if (result.Members.Count > 0 || result.Clients.Count > 0)
            {
                ConsoleOutput.PrintRow("Password", result.Password);
            }

            foreach (var client in result.Clients)
            {
                ConsoleOutput.PrintRow("Client", $"{client.OrganizationId} {client.OwnerEmail}");
            }

            ConsoleOutput.PrintMangleMap(deps);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync($"Error: {ex.Message}");
            Environment.Exit(1);
        }
    }
}
