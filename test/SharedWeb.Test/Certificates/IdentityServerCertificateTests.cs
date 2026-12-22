using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Storage.Blobs;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.SharedWeb.Certificates;
using Bit.SharedWeb.Utilities;
using Bit.Test.Common.Helpers;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Duende.IdentityServer.Stores;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Bit.SharedWeb.Test.Certificates;

public class IdentityServerCertificateTests : IClassFixture<IdentityServerCertificateTests.AzuriteFixture>
{
    private const string Password = "Test-Certificate-Password1";

    private readonly AzuriteFixture _azurite;

    public IdentityServerCertificateTests(AzuriteFixture azurite)
    {
        _azurite = azurite;
    }

    [Fact]
    public async Task Cloud_WithStorageAndPassword_LoadsIdentityPfxBlob()
    {
        using var expected = TestCertificates.Create();
        await _azurite.ResetAsync(expected, Password);

        var globalSettings = CloudSettings(Password, null);

        using var actual = CoreHelpers.GetIdentityServerCertificate(globalSettings);

        Assert.NotNull(actual);
        Assert.Equal(expected.Thumbprint, actual.Thumbprint);
    }

    [Fact]
    public async Task Cloud_WithCustomBlobName_LoadsThatBlob()
    {
        using var expected = TestCertificates.Create();
        await _azurite.ResetAsync(expected, Password, blobName: "rotated.pfx");

        var globalSettings = CloudSettings(Password, null);
        globalSettings.IdentityServer.BlobName = "rotated.pfx";

        using var actual = CoreHelpers.GetIdentityServerCertificate(globalSettings);

        Assert.NotNull(actual);
        Assert.Equal(expected.Thumbprint, actual.Thumbprint);
    }

    [Fact]
    public async Task Cloud_WithCustomBlobNameNotInStorage_ReturnsNullWithoutUsingIdentityPfx()
    {
        using var certificate = TestCertificates.Create();
        await _azurite.ResetAsync(certificate, Password);

        var globalSettings = CloudSettings(Password, null);
        globalSettings.IdentityServer.BlobName = "rotated.pfx";

        Assert.Null(CoreHelpers.GetIdentityServerCertificate(globalSettings));
    }

    [Fact]
    public async Task SelfHosted_WithStorageAndPassword_IgnoresTheBlob()
    {
        using var certificate = TestCertificates.Create();
        await _azurite.ResetAsync(certificate, Password);

        var globalSettings = CloudSettings(Password, null);
        globalSettings.SelfHosted = true;
        globalSettings.IdentityServer.CertificateLocation =
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-missing.pfx");

        Assert.Null(CoreHelpers.GetIdentityServerCertificate(globalSettings));
    }

    [Fact]
    public async Task Cloud_ThumbprintNotInStoreWithLoadableBlob_ReturnsNullWithoutUsingTheBlob()
    {
        using var certificate = TestCertificates.Create();
        using var unstored = TestCertificates.Create("CN=Bitwarden Test Unstored");
        await _azurite.ResetAsync(certificate, Password);

        var globalSettings = CloudSettings(Password, unstored.Thumbprint);

        Assert.Null(CoreHelpers.GetIdentityServerCertificate(globalSettings));
    }

    [Fact]
    public async Task Cloud_PlaceholderThumbprintWithLoadableBlob_LoadsTheBlob()
    {
        using var expected = TestCertificates.Create();
        await _azurite.ResetAsync(expected, Password);

        var globalSettings = CloudSettings(Password, "REPLACE");

        using var actual = CoreHelpers.GetIdentityServerCertificate(globalSettings);

        Assert.NotNull(actual);
        Assert.Equal(expected.Thumbprint, actual.Thumbprint);
    }

    [Theory]
    [InlineData("WrongPassword")]
    [InlineData("MissingBlob")]
    [InlineData("MissingContainer")]
    public async Task Cloud_BlobCannotBeLoaded_ReturnsNull(string scenario)
    {
        using var certificate = TestCertificates.Create();
        switch (scenario)
        {
            case "WrongPassword":
                await _azurite.ResetAsync(certificate, "Another-Certificate-Password1");
                break;
            case "MissingBlob":
                await _azurite.ResetAsync(null, null);
                break;
            default:
                await _azurite.ResetAsync(null, null, createContainer: false);
                break;
        }

        var globalSettings = CloudSettings(Password, null);

        Assert.Null(CoreHelpers.GetIdentityServerCertificate(globalSettings));
    }

    [Fact]
    public async Task Cloud_PlaceholderPasswordWithLoadableBlob_ReturnsNull()
    {
        using var certificate = TestCertificates.Create();
        await _azurite.ResetAsync(certificate, "secret");

        var globalSettings = CloudSettings("secret", null);

        Assert.Null(CoreHelpers.GetIdentityServerCertificate(globalSettings));
    }

    [Fact]
    public async Task AddIdentityServerCertificate_WithCertificate_RegistersItAsTheSigningKey()
    {
        using var certificate = TestCertificates.Create();
        var globalSettings = new GlobalSettings
        {
            SelfHosted = true,
            IdentityServer =
            {
                CertificateLocation = TestCertificates.WritePfx(certificate, Password),
                CertificatePassword = Password,
                CertificateThumbprint = null,
            },
        };

        using var provider = BuildProvider("Production", globalSettings);

        var credential = await provider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);

        Assert.Equal(certificate.Thumbprint + "RS256", credential.Kid);
    }

    [Fact]
    public async Task AddIdentityServerCertificate_DevelopmentWithCertificate_RegistersItAsTheSigningKey()
    {
        using var certificate = TestCertificates.Create();
        var globalSettings = NoCertificateSettings();
        globalSettings.SelfHosted = true;
        globalSettings.IdentityServer.CertificateLocation = TestCertificates.WritePfx(certificate, Password);
        globalSettings.IdentityServer.CertificatePassword = Password;

        using var provider = BuildProvider("Development", globalSettings);

        var credential = await provider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);

        Assert.Equal(certificate.Thumbprint + "RS256", credential.Kid);
    }

    [Fact]
    public async Task AddIdentityServerCertificate_DevelopmentWithNoCertificate_RegistersADeveloperKey()
    {
        var globalSettings = NoCertificateSettings();

        using var provider = BuildProvider("Development", globalSettings);

        var credential = await provider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);

        Assert.NotNull(credential);
        Assert.False(string.IsNullOrEmpty(credential.Kid));
    }

    [Fact]
    public async Task AddIdentityServerCertificate_DevelopmentWithDirectory_PersistsTheSigningKey()
    {
        var directory = CreateTempDirectory();
        try
        {
            var globalSettings = NoCertificateSettings();
            globalSettings.DevelopmentDirectory = directory;

            using var provider = BuildProvider("Development", globalSettings);

            var credential = await provider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);

            Assert.NotNull(credential);
            Assert.True(File.Exists(Path.Combine(directory, "signingkey.jwk")));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void AddIdentityServerCertificate_NotDevelopmentWithDirectoryAndNoCertificate_ThrowsAndWritesNoKey(
        string environmentName)
    {
        var directory = CreateTempDirectory();
        try
        {
            var globalSettings = NoCertificateSettings();
            globalSettings.DevelopmentDirectory = directory;

            var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider(environmentName, globalSettings));

            Assert.Equal(
            "No Identity signing certificate loaded from globalSettings:identityServer. A self-hosted host must set certificateLocation and certificatePassword, and the file must exist. A cloud host must set blobName and certificatePassword, and the blob must exist. Check that the password is correct.",
            exception.Message);
            Assert.False(File.Exists(Path.Combine(directory, "signingkey.jwk")));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void AddIdentityServerCertificate_ProductionWithNoCertificate_Throws()
    {
        var globalSettings = NoCertificateSettings();

        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider("Production", globalSettings));

        Assert.Equal(
            "No Identity signing certificate loaded from globalSettings:identityServer. A self-hosted host must set certificateLocation and certificatePassword, and the file must exist. A cloud host must set blobName and certificatePassword, and the blob must exist. Check that the password is correct.",
            exception.Message);
    }

    [Fact]
    public void AddIdentityServerCertificate_ProductionWithRootFileWithWrongPassword_ThrowsWithPath()
    {
        using var certificate = TestCertificates.Create();
        var globalSettings = SelfHostedSettings(certificate);
        globalSettings.IdentityServer.CertificatePassword = "Wrong-Certificate-Password1";

        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider("Production", globalSettings));

        Assert.Contains("globalSettings:identityServer did not load", exception.Message);
        Assert.IsType<CryptographicException>(exception.InnerException);
    }

    [Fact]
    public async Task AddIdentityServerCertificate_StagedAndRetired_ArePublished_ActiveSigns()
    {
        using var active = TestCertificates.Create("CN=Bitwarden Test Active");
        using var staged = TestCertificates.Create("CN=Bitwarden Test Staged");
        using var retired = TestCertificates.Create("CN=Bitwarden Test Retired");
        var globalSettings = SelfHostedSettings(active);
        globalSettings.IdentityServer.FutureCertificate = FutureSlot(staged, active: false);
        globalSettings.IdentityServer.ValidationCertificates = [RetiredEntry(retired)];

        using var provider = BuildProvider("Production", globalSettings);

        var credential = await provider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);
        Assert.Equal(KeyId(active), credential.Kid);
        Assert.Equivalent(new[] { KeyId(active), KeyId(staged), KeyId(retired) },
            await GetPublishedKeyIdsAsync(provider), strict: true);
    }

    [Fact]
    public async Task AddIdentityServerCertificate_DuplicateThumbprints_PublishedOnce()
    {
        using var active = TestCertificates.Create("CN=Bitwarden Test Active");
        using var staged = TestCertificates.Create("CN=Bitwarden Test Staged");
        var globalSettings = SelfHostedSettings(active);
        globalSettings.IdentityServer.FutureCertificate = FutureSlot(staged, active: false);
        globalSettings.IdentityServer.ValidationCertificates = [RetiredEntry(active), RetiredEntry(staged)];

        using var provider = BuildProvider("Production", globalSettings);

        Assert.Equivalent(new[] { KeyId(active), KeyId(staged) }, await GetPublishedKeyIdsAsync(provider),
            strict: true);
    }

    [Fact]
    public async Task AddIdentityServerCertificate_StagedKeyId_EqualsKeyIdAfterPromotion()
    {
        using var current = TestCertificates.Create("CN=Bitwarden Test Current");
        using var next = TestCertificates.Create("CN=Bitwarden Test Next");
        var stagedSettings = SelfHostedSettings(current);
        stagedSettings.IdentityServer.FutureCertificate = FutureSlot(next, active: false);
        var promotedSettings = SelfHostedSettings(current);
        promotedSettings.IdentityServer.FutureCertificate = FutureSlot(next, active: true);

        using var stagedProvider = BuildProvider("Production", stagedSettings);
        using var promotedProvider = BuildProvider("Production", promotedSettings);

        var stagedKeyIds = await GetPublishedKeyIdsAsync(stagedProvider);
        var promotedCredential =
            await promotedProvider.GetRequiredService<ISigningCredentialStore>().GetSigningCredentialsAsync(CancellationToken.None);
        Assert.Contains(promotedCredential.Kid, stagedKeyIds);
        Assert.NotEqual(KeyId(current), promotedCredential.Kid);
    }

    [Fact]
    public void AddIdentityServerCertificate_RegistersOneIdentitySigningReport()
    {
        using var active = TestCertificates.Create("CN=Bitwarden Test Active");
        using var staged = TestCertificates.Create("CN=Bitwarden Test Staged");
        using var retired = TestCertificates.Create("CN=Bitwarden Test Retired");
        var globalSettings = SelfHostedSettings(active);
        globalSettings.IdentityServer.FutureCertificate = FutureSlot(staged, active: false);
        globalSettings.IdentityServer.ValidationCertificates = [RetiredEntry(retired)];

        using var provider = BuildProvider("Production", globalSettings);

        var report = Assert.Single(provider.GetServices<CertificateSourceReport>());
        Assert.Equal(CertificateRole.IdentitySigning, report.Role);
        Assert.Equal(active.Thumbprint, report.Active?.Thumbprint);
        Assert.Equal(staged.Thumbprint, Assert.Single(report.Staged).Thumbprint);
        Assert.Equal(retired.Thumbprint, Assert.Single(report.Retired).Thumbprint);
        Assert.False(report.IsFallback);
    }

    [Fact]
    public void AddIdentityServerCertificate_DevelopmentWithNoCertificate_RegistersAReportWithNoActive()
    {
        using var provider = BuildProvider("Development", NoCertificateSettings());

        var report = Assert.Single(provider.GetServices<CertificateSourceReport>());
        Assert.Equal(CertificateRole.IdentitySigning, report.Role);
        Assert.Null(report.Active);
    }

    private static GlobalSettings SelfHostedSettings(X509Certificate2 active) => new()
    {
        SelfHosted = true,
        IdentityServer =
        {
            CertificateLocation = TestCertificates.WritePfx(active, Password),
            CertificatePassword = Password,
            CertificateThumbprint = null,
        },
    };

    private static GlobalSettings.FutureCertificateSettings FutureSlot(X509Certificate2 certificate, bool active) => new()
    {
        CertificateLocation = TestCertificates.WritePfx(certificate, Password),
        CertificatePassword = Password,
        Enabled = true,
        Active = active,
    };

    private static GlobalSettings.RetiredCertificateSettings RetiredEntry(X509Certificate2 certificate) => new()
    {
        CertificateLocation = TestCertificates.WritePfx(certificate, Password),
        CertificatePassword = Password,
    };

    private static string KeyId(X509Certificate2 certificate) => certificate.Thumbprint + "RS256";

    private static async Task<List<string>> GetPublishedKeyIdsAsync(ServiceProvider provider)
    {
        var keyIds = new List<string>();
        foreach (var store in provider.GetServices<IValidationKeysStore>())
        {
            keyIds.AddRange((await store.GetValidationKeysAsync(CancellationToken.None)).Select(key => key.Key.KeyId));
        }
        return keyIds;
    }

    private static GlobalSettings NoCertificateSettings()
    {
        var globalSettings = new GlobalSettings
        {
            SelfHosted = false,
            DevelopmentDirectory = null,
            IdentityServer =
            {
                CertificateLocation = "identity.pfx",
                CertificatePassword = null,
                CertificateThumbprint = null,
            },
        };
        globalSettings.Storage.ConnectionString = null;
        return globalSettings;
    }

    private static ServiceProvider BuildProvider(string environmentName, GlobalSettings globalSettings)
    {
        var environment = Substitute.For<IWebHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityServer().AddIdentityServerCertificate(environment, globalSettings);
        return services.BuildServiceProvider();
    }

    private GlobalSettings CloudSettings(string password, string thumbprint)
    {
        var globalSettings = new GlobalSettings
        {
            SelfHosted = false,
            IdentityServer =
            {
                CertificateLocation = "identity.pfx",
                CertificatePassword = password,
                CertificateThumbprint = thumbprint,
            },
        };
        globalSettings.Storage.ConnectionString = _azurite.ConnectionString;
        return globalSettings;
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bw-identity-development-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    public sealed class AzuriteFixture : IAsyncLifetime
    {
        private readonly IContainer _container = new ContainerBuilder(TestContainerImages.Azurite)
            .WithPortBinding(10000, true)
            .Build();

        public string ConnectionString { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            await _container.StartAsync();
            ConnectionString = $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint=http://{_container.Hostname}:{_container.GetMappedPublicPort(10000)}/devstoreaccount1;";
        }

        public async Task DisposeAsync() => await _container.DisposeAsync();

        public async Task ResetAsync(X509Certificate2 certificate, string password, bool createContainer = true,
            string blobName = "identity.pfx")
        {
            var container = new BlobServiceClient(ConnectionString).GetBlobContainerClient("certificates");
            await container.DeleteIfExistsAsync();
            if (!createContainer)
            {
                return;
            }

            await container.CreateAsync();
            if (certificate != null)
            {
                await container.UploadBlobAsync(blobName,
                    new BinaryData(certificate.Export(X509ContentType.Pfx, password)));
            }
        }
    }
}
