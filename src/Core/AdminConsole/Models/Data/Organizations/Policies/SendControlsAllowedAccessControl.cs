namespace Bit.Core.AdminConsole.Models.Data.Organizations.Policies;

/// <summary>
/// Access control a Send must use under the Send Controls policy.
/// </summary>
/// <remarks>
/// Values must be declared from least to most restrictive. <c>SendControlsPolicyRequirementFactory</c>
/// resolves multiple organizations' policies by taking the highest value, so a new value that is not
/// strictly more restrictive than the one before it (for example "password or email") will break that
/// logic and requires updating the factory.
/// </remarks>
public enum SendWhoCanAccessType
{
    Any,
    PasswordProtected,
    SpecificPeople
}
