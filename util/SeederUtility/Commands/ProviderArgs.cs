using Bit.Seeder.Options;
using CommandDotNet;

namespace Bit.SeederUtility.Commands;

/// <summary>
/// CLI argument model for the provider command.
/// Maps to <see cref="ProviderOptions"/> for the Seeder library.
/// </summary>
public class ProviderArgs : IArgumentModel
{
    [Option('n', "name", Description = "Name of provider")]
    public required string Name { get; set; }

    [Option('d', "domain", Description = "Email domain for the admin, whose email is admin@<domain>. Must end with .example")]
    public required string Domain { get; set; }

    [Option("teams-seats", Description = "Seat minimum of the Teams (Monthly) plan")]
    public int TeamsSeats { get; set; } = 10;

    [Option("enterprise-seats", Description = "Seat minimum of the Enterprise (Monthly) plan")]
    public int EnterpriseSeats { get; set; } = 10;

    [Option("clients", Description = "Number of client organizations to create, alternating between Teams and Enterprise (default: 0)")]
    public int? Clients { get; set; }

    [Option("password", Description = "Password for the admin and every client member (default: asdfasdfasdf)")]
    public string? Password { get; set; }

    [Option("mangle", Description = "Enable mangling for test isolation")]
    public bool Mangle { get; set; }

    public void Validate()
    {
        if (!Domain.EndsWith(".example", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Domain must end with '.example' (RFC 2606). Example: acme-msp.example");
        }

        if (TeamsSeats <= 0 || EnterpriseSeats <= 0)
        {
            throw new ArgumentException("--teams-seats and --enterprise-seats must be greater than zero.");
        }

        if (Clients < 0)
        {
            throw new ArgumentException("--clients must be greater than zero.");
        }
    }

    public ProviderOptions ToOptions() => new()
    {
        Name = Name,
        Domain = Domain,
        TeamsSeatMinimum = TeamsSeats,
        EnterpriseSeatMinimum = EnterpriseSeats,
        Clients = Clients ?? 0,
        Password = Password
    };
}
