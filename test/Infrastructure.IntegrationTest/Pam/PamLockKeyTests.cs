using Bit.Infrastructure.EntityFramework.Pam.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam;

public class PamLockKeyTests
{
    private static readonly Guid _requesterId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly Guid _cipherId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

    // The stored procedures build the same text with CONCAT, which writes each uniqueidentifier in upper case.
    private const string AccessName =
        "PamAccess:0F8FAD5B-D9CB-469F-A165-70867728950E:7C9E6679-7425-40DE-944B-E07FC1F90AE7";
    private const string CipherName = "PamCipher:7C9E6679-7425-40DE-944B-E07FC1F90AE7";

    // These values come from "printf '%s' <text> | shasum -a 256", not from the code under test.
    // The Postgres key is the first 16 hex characters of the hash, read as a signed Int64.
    private const long AccessPostgresKey = -7973243213296901686;
    private const long CipherPostgresKey = -7065845915380997074;
    // The MySQL name hashes "vault_pam/<name>" or "other_db/<name>".
    private const string AccessMySqlName = "bwpam:13A88D728E69FD6653A00E5D6CCF5CDF";
    private const string AccessMySqlNameInOtherDatabase = "bwpam:1EBBF341F8DFEA40A01A9A0E2CCA30D9";
    private const string CipherMySqlName = "bwpam:E2DEF1D1A3AC3481626046B6F859082C";

    [Fact]
    public void Access_WritesTheProcedureNameWithUpperCaseGuids_AndComesFirst()
    {
        var key = PamLockKey.Access(_requesterId, _cipherId);

        Assert.Equal(AccessName, key.Name);
        Assert.Equal(0, key.Order);
    }

    [Fact]
    public void Cipher_WritesTheProcedureNameWithAnUpperCaseGuid_AndComesAfterAccess()
    {
        var key = PamLockKey.Cipher(_cipherId);

        Assert.Equal(CipherName, key.Name);
        Assert.Equal(1, key.Order);
        Assert.True(key.Order > PamLockKey.Access(_requesterId, _cipherId).Order);
    }

    [Fact]
    public void PostgresKey_IsTheFirstEightBytesOfTheSha256OfTheName()
    {
        Assert.Equal(AccessPostgresKey, PamLockKey.Access(_requesterId, _cipherId).PostgresKey);
        Assert.Equal(CipherPostgresKey, PamLockKey.Cipher(_cipherId).PostgresKey);
    }

    [Fact]
    public void MySqlName_IsAHashOfTheDatabaseAndTheName_With38Characters()
    {
        var access = PamLockKey.Access(_requesterId, _cipherId).MySqlName("vault_pam");
        var cipher = PamLockKey.Cipher(_cipherId).MySqlName("vault_pam");

        Assert.Equal(AccessMySqlName, access);
        Assert.Equal(CipherMySqlName, cipher);
        Assert.Equal(38, access.Length);
        Assert.Equal(38, cipher.Length);
    }

    [Fact]
    public void MySqlName_InAnotherDatabase_IsAnotherName()
    {
        var key = PamLockKey.Access(_requesterId, _cipherId);

        Assert.Equal(AccessMySqlNameInOtherDatabase, key.MySqlName("other_db"));
        Assert.NotEqual(key.MySqlName("vault_pam"), key.MySqlName("other_db"));
    }
}
