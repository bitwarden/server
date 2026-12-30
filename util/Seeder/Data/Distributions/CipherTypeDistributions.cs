using Bit.Core.Vault.Enums;

namespace Bit.Seeder.Data.Distributions;

/// <summary>
/// Pre-configured cipher type distributions for seeding scenarios.
/// </summary>
public static class CipherTypeDistributions
{
    /// <summary>
    /// Realistic enterprise mix based on typical usage patterns.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>60% <see cref="CipherType.Login"/></description></item>
    /// <item><description>14% <see cref="CipherType.SecureNote"/></description></item>
    /// <item><description>11% <see cref="CipherType.Card"/></description></item>
    /// <item><description>9% <see cref="CipherType.Identity"/></description></item>
    /// <item><description>3% <see cref="CipherType.SSHKey"/></description></item>
    /// <item><description>1% <see cref="CipherType.BankAccount"/></description></item>
    /// <item><description>1% <see cref="CipherType.DriversLicense"/></description></item>
    /// <item><description>1% <see cref="CipherType.Passport"/></description></item>
    /// </list>
    /// </remarks>
    public static Distribution<CipherType> Realistic { get; } = new(
        (CipherType.Login, 0.60),
        (CipherType.BankAccount, 0.01),
        (CipherType.DriversLicense, 0.01),
        (CipherType.Passport, 0.01),
        (CipherType.SecureNote, 0.14),
        (CipherType.Card, 0.11),
        (CipherType.Identity, 0.09),
        (CipherType.SSHKey, 0.03)
    );

    /// <summary>
    /// Login-only distribution for backward compatibility or login-focused testing.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>100% <see cref="CipherType.Login"/></description></item>
    /// </list>
    /// </remarks>
    public static Distribution<CipherType> LoginOnly { get; } = new(
        (CipherType.Login, 1.0)
    );

    /// <summary>
    /// Heavy on secure notes for documentation-focused organizations.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>40% <see cref="CipherType.Login"/></description></item>
    /// <item><description>39% <see cref="CipherType.SecureNote"/></description></item>
    /// <item><description>9% <see cref="CipherType.Card"/></description></item>
    /// <item><description>6% <see cref="CipherType.Identity"/></description></item>
    /// <item><description>3% <see cref="CipherType.SSHKey"/></description></item>
    /// <item><description>1% <see cref="CipherType.BankAccount"/></description></item>
    /// <item><description>1% <see cref="CipherType.DriversLicense"/></description></item>
    /// <item><description>1% <see cref="CipherType.Passport"/></description></item>
    /// </list>
    /// </remarks>
    public static Distribution<CipherType> DocumentationHeavy { get; } = new(
        (CipherType.Login, 0.40),
        (CipherType.BankAccount, 0.01),
        (CipherType.DriversLicense, 0.01),
        (CipherType.Passport, 0.01),
        (CipherType.SecureNote, 0.39),
        (CipherType.Card, 0.09),
        (CipherType.Identity, 0.06),
        (CipherType.SSHKey, 0.03)
    );

    /// <summary>
    /// Developer-focused with more SSH keys.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>50% <see cref="CipherType.Login"/></description></item>
    /// <item><description>19% <see cref="CipherType.SecureNote"/></description></item>
    /// <item><description>4% <see cref="CipherType.Card"/></description></item>
    /// <item><description>4% <see cref="CipherType.Identity"/></description></item>
    /// <item><description>20% <see cref="CipherType.SSHKey"/></description></item>
    /// <item><description>1% <see cref="CipherType.BankAccount"/></description></item>
    /// <item><description>1% <see cref="CipherType.DriversLicense"/></description></item>
    /// <item><description>1% <see cref="CipherType.Passport"/></description></item>
    /// </list>
    /// </remarks>
    public static Distribution<CipherType> DeveloperFocused { get; } = new(
        (CipherType.Login, 0.50),
        (CipherType.BankAccount, 0.01),
        (CipherType.DriversLicense, 0.01),
        (CipherType.Passport, 0.01),
        (CipherType.SecureNote, 0.19),
        (CipherType.Card, 0.04),
        (CipherType.Identity, 0.04),
        (CipherType.SSHKey, 0.20)
    );

    /// <summary>
    /// Every cipher type, weighted toward Bank Account, Driver's License and Passport.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>60% <see cref="CipherType.Login"/></description></item>
    /// <item><description>10% <see cref="CipherType.SecureNote"/></description></item>
    /// <item><description>7% <see cref="CipherType.Card"/></description></item>
    /// <item><description>6% <see cref="CipherType.Identity"/></description></item>
    /// <item><description>2% <see cref="CipherType.SSHKey"/></description></item>
    /// <item><description>5% <see cref="CipherType.BankAccount"/></description></item>
    /// <item><description>5% <see cref="CipherType.DriversLicense"/></description></item>
    /// <item><description>5% <see cref="CipherType.Passport"/></description></item>
    /// </list>
    /// </remarks>
    public static Distribution<CipherType> AllTypes { get; } = new(
        (CipherType.Login, 0.60),
        (CipherType.BankAccount, 0.05),
        (CipherType.DriversLicense, 0.05),
        (CipherType.Passport, 0.05),
        (CipherType.SecureNote, 0.10),
        (CipherType.Card, 0.07),
        (CipherType.Identity, 0.06),
        (CipherType.SSHKey, 0.02)
    );
}
