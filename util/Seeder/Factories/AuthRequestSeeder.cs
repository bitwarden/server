using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Enums;
using Bit.Core.Utilities;

namespace Bit.Seeder.Factories;

internal static class AuthRequestSeeder
{
    internal static AuthRequest CreatePending(
        Guid userId,
        Guid? organizationId,
        AuthRequestType type,
        DeviceType requestDeviceType,
        string requestDeviceIdentifier,
        string requestIpAddress,
        string? requestCountryName,
        string publicKey,
        string accessCode)
    {
        return new AuthRequest
        {
            Id = CombGuid.Generate(),
            UserId = userId,
            OrganizationId = organizationId,
            Type = type,
            RequestDeviceType = requestDeviceType,
            RequestDeviceIdentifier = requestDeviceIdentifier,
            RequestIpAddress = requestIpAddress,
            RequestCountryName = requestCountryName,
            AccessCode = accessCode,
            PublicKey = publicKey,
            CreationDate = DateTime.UtcNow,
        };
    }
}
