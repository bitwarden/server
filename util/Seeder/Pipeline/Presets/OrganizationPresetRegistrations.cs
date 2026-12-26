namespace Bit.Seeder.Pipeline.Presets;

internal static class OrganizationPresetRegistrations
{
    internal static IReadOnlyList<IPresetRegistration> InStepOrder { get; } =
    [
        new OrganizationRegistration(),
        new PoliciesRegistration(),
        new ClaimedDomainsRegistration(),
        new SsoRegistration(),
        new RosterRegistration(),
        new GeneratorRegistration(),
        // Before Secrets Manager, whose seat check divides by the status mix total that this validates.
        new UsersRegistration(),
        new AccessRegistration(),
        new CiphersRegistration(),
        new SecretsManagerRegistration(),
        new DefaultCollectionsRegistration(),
        new PersonalCiphersRegistration()
    ];
}
