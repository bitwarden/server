using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Auth;

public class WebAuthnCredentialSchemaTests
{
    // EncryptedStringLength on the WebAuthn request models.
    private const int _apiMaxLength = 10000;

    public static TheoryData<Type> Snapshots() => new()
    {
        typeof(Bit.MySqlMigrations.DatabaseContextFactory).Assembly.GetType("Bit.MySqlMigrations.Migrations.DatabaseContextModelSnapshot")!,
        typeof(Bit.PostgresMigrations.DatabaseContextFactory).Assembly.GetType("Bit.PostgresMigrations.Migrations.DatabaseContextModelSnapshot")!,
        typeof(Bit.SqliteMigrations.DatabaseContextFactory).Assembly.GetType("Bit.SqliteMigrations.Migrations.DatabaseContextModelSnapshot")!,
    };

    // A composite ML-KEM UnsignedSharedKey is about 2500 characters.
    [Theory]
    [MemberData(nameof(Snapshots))]
    public void EncryptedUserKey_FitsApiMaxLength(Type snapshotType)
    {
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var entity = snapshot.Model.FindEntityType("Bit.Infrastructure.EntityFramework.Auth.Models.WebAuthnCredential");

        var maxLength = entity!.FindProperty("EncryptedUserKey")!.GetMaxLength();

        Assert.True(maxLength is null || maxLength >= _apiMaxLength, $"MaxLength is {maxLength}");
    }
}
