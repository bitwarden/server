using Bit.Core.Settings;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bit.Core.Test.Settings;

public class GlobalSettingsTests
{
    [Fact]
    public void SsoSettings_Rsa15DeprecationDate_DefaultsToJanuary192027()
    {
        Assert.Equal("January 19, 2027", new GlobalSettings().Sso.Rsa15DeprecationDate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void SsoSettings_Rsa15DeprecationDate_EmptyOrWhitespace_ReturnsDefault(string? value)
    {
        var settings = new GlobalSettings.SsoSettings { Rsa15DeprecationDate = value };

        Assert.Equal("January 19, 2027", settings.Rsa15DeprecationDate);
    }

    [Fact]
    public void SsoSettings_Rsa15DeprecationDate_ConfiguredValue_ReturnsValue()
    {
        var settings = new GlobalSettings.SsoSettings { Rsa15DeprecationDate = "March 3, 2030" };

        Assert.Equal("March 3, 2030", settings.Rsa15DeprecationDate);
    }

    public class WebAuthnSettingsTests
    {
        private const string _excludedAlgorithmsKey = "GlobalSettings:webAuthn:excludedRegistrationAlgorithms";

        /// <summary>
        /// Binds configuration the same way the server does at startup, so a binding failure here is a startup
        /// failure.
        /// </summary>
        private static GlobalSettings Bind(params string[] excludedAlgorithms)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(excludedAlgorithms.Select((value, i) =>
                    new KeyValuePair<string, string?>($"{_excludedAlgorithmsKey}:{i}", value)))
                .Build();
            var globalSettings = new GlobalSettings();
            ConfigurationBinder.Bind(configuration.GetSection("GlobalSettings"), globalSettings);
            return globalSettings;
        }

        [Fact]
        public void ExcludedRegistrationAlgorithms_NotConfigured_IsEmpty()
        {
            var settings = Bind().WebAuthn;

            Assert.Empty(settings.ExcludedRegistrationAlgorithms);
            Assert.Empty(settings.ExcludedRegistrationCoseAlgorithms);
        }

        [Fact]
        public void ExcludedRegistrationAlgorithms_ConfiguredByName_BindsAlgorithms()
        {
            var settings = Bind("ES256", "EdDSA").WebAuthn;

            Assert.Equal(new[] { "ES256", "EdDSA" }, settings.ExcludedRegistrationAlgorithms);
            Assert.Equal([COSE.Algorithm.ES256, COSE.Algorithm.EdDSA], settings.ExcludedRegistrationCoseAlgorithms);
        }

        [Theory]
        [InlineData("es256")]
        [InlineData(" ES256 ")]
        public void ExcludedRegistrationAlgorithms_NameWithOtherCaseOrSpaces_BindsAlgorithm(string name)
        {
            Assert.Equal([COSE.Algorithm.ES256], Bind(name).WebAuthn.ExcludedRegistrationCoseAlgorithms);
        }

        /// <summary>
        /// An entry that is not an algorithm name stops startup, so a mistake cannot leave an algorithm accepted.
        /// Numbers are not accepted, also the number of a known algorithm such as -7 (ES256).
        /// </summary>
        [Theory]
        [InlineData("ES265")]
        [InlineData("-7")]
        [InlineData("-77")]
        [InlineData("")]
        public void ExcludedRegistrationAlgorithms_EntryNotAnAlgorithmName_FailsToBind(string value)
        {
            var exception = Record.Exception(() => Bind("ES256", value));

            var argumentException = Assert.IsType<ArgumentException>(exception?.GetBaseException());
            Assert.Contains($"'{value}'", argumentException.Message);
        }

        [Fact]
        public void ExcludedRegistrationAlgorithms_SetNameThatIsNotAnAlgorithm_KeepsPreviousValue()
        {
            var settings = new GlobalSettings.WebAuthnSettings { ExcludedRegistrationAlgorithms = ["ES256"] };

            Assert.Throws<ArgumentException>(() => settings.ExcludedRegistrationAlgorithms = ["EdDSA", "ES265"]);

            Assert.Equal(new[] { "ES256" }, settings.ExcludedRegistrationAlgorithms);
            Assert.Equal([COSE.Algorithm.ES256], settings.ExcludedRegistrationCoseAlgorithms);
        }

        [Fact]
        public void ExcludedRegistrationAlgorithms_SetNull_IsEmpty()
        {
            var settings = new GlobalSettings.WebAuthnSettings
            {
                ExcludedRegistrationAlgorithms = ["ES256"],
            };

            settings.ExcludedRegistrationAlgorithms = null!;

            Assert.Empty(settings.ExcludedRegistrationAlgorithms);
            Assert.Empty(settings.ExcludedRegistrationCoseAlgorithms);
        }
    }

    public class SqlSettingsTests
    {
        private const string _testingConnectionString =
            "Server=server;Database=database;User Id=user;Password=password;";

        private const string _testingReadOnlyConnectionString =
            "Server=server_read;Database=database_read;User Id=user_read;Password=password_read;";

        [Fact]
        public void ConnectionString_ValueInDoubleQuotes_Stripped()
        {
            var settings = new GlobalSettings.SqlSettings { ConnectionString = $"\"{_testingConnectionString}\"", };

            Assert.Equal(_testingConnectionString, settings.ConnectionString);
        }

        [Fact]
        public void ConnectionString_ValueWithoutDoubleQuotes_TheSameValue()
        {
            var settings = new GlobalSettings.SqlSettings { ConnectionString = _testingConnectionString };

            Assert.Equal(_testingConnectionString, settings.ConnectionString);
        }

        [Fact]
        public void ConnectionString_SetTwice_ReturnsSecondConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings { ConnectionString = _testingConnectionString };

            Assert.Equal(_testingConnectionString, settings.ConnectionString);

            var newConnectionString = $"{_testingConnectionString}_new";
            settings.ConnectionString = newConnectionString;

            Assert.Equal(newConnectionString, settings.ConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_ValueInDoubleQuotes_Stripped()
        {
            var settings = new GlobalSettings.SqlSettings
            {
                ReadOnlyConnectionString = $"\"{_testingReadOnlyConnectionString}\"",
            };

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_ValueWithoutDoubleQuotes_TheSameValue()
        {
            var settings = new GlobalSettings.SqlSettings
            {
                ReadOnlyConnectionString = _testingReadOnlyConnectionString
            };

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_NotSet_DefaultsToConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings { ConnectionString = _testingConnectionString };

            Assert.Equal(_testingConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_Set_ReturnsReadOnlyConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings
            {
                ConnectionString = _testingConnectionString,
                ReadOnlyConnectionString = _testingReadOnlyConnectionString
            };

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_SetTwice_ReturnsSecondReadOnlyConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings
            {
                ConnectionString = _testingConnectionString,
                ReadOnlyConnectionString = _testingReadOnlyConnectionString
            };

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);

            var newReadOnlyConnectionString = $"{_testingReadOnlyConnectionString}_new";
            settings.ReadOnlyConnectionString = newReadOnlyConnectionString;

            Assert.Equal(newReadOnlyConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_NotSetAndConnectionStringSetTwice_ReturnsSecondConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings { ConnectionString = _testingConnectionString };

            Assert.Equal(_testingConnectionString, settings.ReadOnlyConnectionString);

            var newConnectionString = $"{_testingConnectionString}_new";
            settings.ConnectionString = newConnectionString;

            Assert.Equal(newConnectionString, settings.ReadOnlyConnectionString);
        }

        [Fact]
        public void ReadOnlyConnectionString_SetAndConnectionStringSetTwice_ReturnsReadOnlyConnectionString()
        {
            var settings = new GlobalSettings.SqlSettings
            {
                ConnectionString = _testingConnectionString,
                ReadOnlyConnectionString = _testingReadOnlyConnectionString
            };

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);

            var newConnectionString = $"{_testingConnectionString}_new";
            settings.ConnectionString = newConnectionString;

            Assert.Equal(_testingReadOnlyConnectionString, settings.ReadOnlyConnectionString);
        }
    }
}
