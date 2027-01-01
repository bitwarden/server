using Bit.Seeder.Models;
using Bit.Seeder.Options;
using CommandDotNet;

namespace Bit.SeederUtility.Commands;

/// <summary>
/// CLI argument model for the preset command.
/// Supports loading presets from embedded resources.
/// </summary>
public class PresetArgs : IArgumentModel
{
    [Option("name", Description = "Name of embedded preset to load")]
    public string? Name { get; set; }

    [Option('l', "list", Description = "List all available presets and fixtures")]
    public bool List { get; set; }

    [Option("output", Description = "Output format: text or json (default: text). With --list, json prints the preset catalog. Otherwise json prints the seeded credentials, including master password hashes, decrypted user keys, and any provider key, organization keys and API key, instead of the summary rows.")]
    public string? Output { get; set; }

    public OutputFormat GetOutputFormat() =>
        string.IsNullOrWhiteSpace(Output)
            ? OutputFormat.Text
            : Enum.Parse<OutputFormat>(Output, ignoreCase: true);

    [Option("mangle", Description = "Enable mangling for test isolation")]
    public bool Mangle { get; set; }

    [Option("no-data-protection", Description = "Write User.Key and User.MasterPassword without the server's data protection, so a server with different data-protection keys can read them. DEV/QA only. Not valid for provider presets")]
    public bool NoDataProtection { get; set; }

    [Option("password", Description = "Password for all seeded accounts (default: asdfasdfasdf)")]
    public string? Password { get; set; }

    [Option("org-name", Description = "Override the organization display name from the preset/fixture, or the provider name of a provider preset")]
    public string? OrgName { get; set; }

    [Option("owner-email", Description = "Override the organization owner email (default: owner@<preset-domain>), or the admin email of a provider preset (default: admin@<preset-domain>). Must not already exist in the User table; add --mangle to make repeat runs unique.")]
    public string? OwnerEmail { get; set; }

    [Option("kdf-iterations", Description = "KDF iteration count for all seeded users. Overrides the preset value if specified. Use 600000 for production-realistic e2e testing.")]
    public int? KdfIterations { get; set; }

    [Option("stripe-billing", Description = "Create a real Stripe test-environment customer and subscription for the preset's organization. Requires a sk_test_ key and pricingUri; organization presets only.")]
    public bool StripeBilling { get; set; }

    [Option("skip-trial", Description = "Start the subscription active instead of trialing (charges the Stripe test card). Requires --stripe-billing.")]
    public bool SkipTrial { get; set; }

    [Option("trial-days", Description = "Trial length in days, 1-30 (default: 30). Requires --stripe-billing; not valid with --skip-trial.")]
    public int? TrialDays { get; set; }

    [Option("stripe-card", Description = "Stripe test card: visa (default), mastercard, amex, fails-on-charge, or requires-authentication. Requires --stripe-billing.")]
    public string? StripeCard { get; set; }

    [Option("stripe-address", Description = "Billing address: us (default), us-alaska, de, de-vat, or ph. Requires --stripe-billing.")]
    public string? StripeAddress { get; set; }

    /// <summary>
    /// Billing configuration for this run, or null when <c>--stripe-billing</c> was not requested.
    /// </summary>
    public StripeBillingOptions? ToStripeBillingOptions() =>
        StripeBillingArgs.ToOptions(StripeBilling, SkipTrial, TrialDays, StripeCard, StripeAddress);

    public void Validate()
    {
        if (!string.IsNullOrWhiteSpace(Output)
            && !Enum.TryParse<OutputFormat>(Output, ignoreCase: true, out _))
        {
            throw new ArgumentException($"Unrecognized output format '{Output}'. Allowed: text, json.");
        }

        // Before the --list short-circuit: `--list --trial-days 99` should not silently pass.
        StripeBillingArgs.Validate(StripeBilling, SkipTrial, TrialDays, StripeCard, StripeAddress);

        if (List)
        {
            return;
        }

        if (string.IsNullOrEmpty(Name))
        {
            throw new ArgumentException("--name must be specified. Use --list to see available presets.");
        }

        if (KdfIterations.HasValue && KdfIterations.Value < 5_000)
        {
            throw new ArgumentException("KDF iterations must be at least 5,000.");
        }

        if (!string.IsNullOrWhiteSpace(OwnerEmail) && !OwnerEmail.Contains('@'))
        {
            throw new ArgumentException("--owner-email must be a valid email address (must contain '@').");
        }
    }

    /// <summary>
    /// Rejects the flags that a preset of <paramref name="kind"/> does not support.
    /// </summary>
    public void ValidateFor(PresetKind kind)
    {
        if (StripeBilling && kind == PresetKind.Individual)
        {
            throw new ArgumentException(
                $"--stripe-billing is not supported for individual preset '{Name}'. " +
                "Only organization presets can be billed; for a billed premium user, run " +
                "'individual --subscription premium --stripe-billing'.");
        }

        if (StripeBilling && kind == PresetKind.Provider)
        {
            throw new ArgumentException(
                $"--stripe-billing is not supported for provider preset '{Name}'. Only organization presets can be billed.");
        }

        if (NoDataProtection && kind == PresetKind.Provider)
        {
            throw new ArgumentException(
                $"--no-data-protection is not supported for provider preset '{Name}'. " +
                "Provider members are always saved with data protection.");
        }
    }
}
