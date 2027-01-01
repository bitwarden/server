using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Seeder.Options;
using CommandDotNet;

namespace Bit.SeederUtility.Commands;

/// <summary>
/// CLI argument model for the provider command.
/// Maps to <see cref="ProviderOptions"/> for the Seeder library.
/// </summary>
public class ProviderArgs : IArgumentModel
{
    private const int _defaultSeatMinimum = 10;

    [Option('n', "name", Description = "Name of provider")]
    public required string Name { get; set; }

    [Option('d', "domain", Description = "Email domain. The first admin's email is admin@<domain>, and each client's domain is client<n>.<domain>. Must end with .example")]
    public required string Domain { get; set; }

    [Option("type", Description = "Provider type: msp, business-unit, or reseller. A reseller has no members and no plans.")]
    public string Type { get; set; } = "msp";

    [Option("teams-seats", Description = "Seat minimum of the Teams (Monthly) plan (default: 10). Only valid with --type msp.")]
    public int? TeamsSeats { get; set; }

    [Option("enterprise-seats", Description = "Seat minimum of the Enterprise (Monthly) plan (default: 10). Not valid with --type reseller.")]
    public int? EnterpriseSeats { get; set; }

    [Option("clients", Description = "Number of client organizations to create (default: 0). An MSP's clients alternate between Teams and Enterprise; a Business Unit's or Reseller's are all Enterprise.")]
    public int? Clients { get; set; }

    [Option("service-users", Description = "Number of confirmed service users to create, as service-user<n>@<domain> (default: 0). Not valid with --type reseller.")]
    public int? ServiceUsers { get; set; }

    [Option("admins", Description = "Number of confirmed provider admins to create besides admin@<domain>, as admin<n>@<domain> (default: 0). Not valid with --type reseller.")]
    public int? Admins { get; set; }

    [Option("password", Description = "Password for every provider member and client member (default: asdfasdfasdf)")]
    public string? Password { get; set; }

    [Option("mangle", Description = "Enable mangling for test isolation")]
    public bool Mangle { get; set; }

    public void Validate()
    {
        if (!Domain.EndsWith(".example", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Domain must end with '.example' (RFC 2606). Example: acme-msp.example");
        }

        var type = ParseType(Type);

        if (TeamsSeats is not null && type != ProviderType.Msp)
        {
            throw new ArgumentException(
                "--teams-seats applies only to --type msp. No other type has a Teams (Monthly) plan.");
        }

        if (EnterpriseSeats is not null && type == ProviderType.Reseller)
        {
            throw new ArgumentException("--enterprise-seats does not apply to --type reseller, which has no plans.");
        }

        if ((ServiceUsers ?? Admins) is not null && type == ProviderType.Reseller)
        {
            throw new ArgumentException(
                "--service-users and --admins do not apply to --type reseller, which has no members.");
        }

        if (TeamsSeats <= 0 || EnterpriseSeats <= 0)
        {
            throw new ArgumentException("--teams-seats and --enterprise-seats must be greater than zero.");
        }

        if (Clients < 0)
        {
            throw new ArgumentException("--clients must be zero or greater.");
        }

        if (ServiceUsers < 0 || Admins < 0)
        {
            throw new ArgumentException("--service-users and --admins must be zero or greater.");
        }
    }

    public ProviderOptions ToOptions() => new()
    {
        Name = Name,
        Domain = Domain,
        Type = ParseType(Type),
        TeamsSeatMinimum = TeamsSeats ?? _defaultSeatMinimum,
        EnterpriseSeatMinimum = EnterpriseSeats ?? _defaultSeatMinimum,
        Clients = Clients ?? 0,
        ServiceUsers = ServiceUsers ?? 0,
        ExtraAdmins = Admins ?? 0,
        Password = Password
    };

    private static ProviderType ParseType(string type) => type.ToLowerInvariant() switch
    {
        "msp" => ProviderType.Msp,
        "business-unit" => ProviderType.BusinessUnit,
        "reseller" => ProviderType.Reseller,
        _ => throw new ArgumentException($"Unknown provider type '{type}'. Use: msp, business-unit, or reseller")
    };
}
