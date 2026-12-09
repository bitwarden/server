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
        private const string _algorithmsNeedingReviewKey = "GlobalSettings:webAuthn:algorithmsNeedingReview";

        /// <summary>
        /// Binds configuration the same way the server does at startup, so a binding failure here is a startup
        /// failure.
        /// </summary>
        private static GlobalSettings Bind(params string[] algorithmsNeedingReview)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(algorithmsNeedingReview.Select((value, i) =>
                    new KeyValuePair<string, string?>($"{_algorithmsNeedingReviewKey}:{i}", value)))
                .Build();
            return Bind(configuration);
        }

        private static GlobalSettings Bind(IConfiguration configuration)
        {
            var globalSettings = new GlobalSettings();
            ConfigurationBinder.Bind(configuration.GetSection("GlobalSettings"), globalSettings);
            return globalSettings;
        }

        [Fact]
        public void AlgorithmsNeedingReview_NotConfigured_IsEmpty()
        {
            var settings = Bind().WebAuthn;

            Assert.Empty(settings.AlgorithmsNeedingReview);
            Assert.Empty(settings.CoseAlgorithmsNeedingReview);
        }

        [Fact]
        public void AlgorithmsNeedingReview_ConfiguredByName_BindsAlgorithms()
        {
            var settings = Bind("RS256", "ES384").WebAuthn;

            Assert.Equal(new[] { "RS256", "ES384" }, settings.AlgorithmsNeedingReview);
            Assert.Equal([COSE.Algorithm.RS256, COSE.Algorithm.ES384], settings.CoseAlgorithmsNeedingReview);
        }

        [Theory]
        [InlineData("rs256")]
        [InlineData(" RS256 ")]
        public void AlgorithmsNeedingReview_NameWithOtherCaseOrSpaces_BindsAlgorithm(string name)
        {
            Assert.Equal([COSE.Algorithm.RS256], Bind(name).WebAuthn.CoseAlgorithmsNeedingReview);
        }

        /// <summary>
        /// Operators set the setting as environment variables, with <c>__</c> between the parts of the name and the
        /// array index as the last part.
        /// </summary>
        [Fact]
        public void AlgorithmsNeedingReview_ConfiguredAsEnvironmentVariables_BindsAlgorithms()
        {
            // A prefix that only this test uses, so that other tests do not read the variables.
            var prefix = $"BitTest{Guid.NewGuid():N}_";
            var variables = new[]
            {
                $"{prefix}globalSettings__webAuthn__algorithmsNeedingReview__0",
                $"{prefix}globalSettings__webAuthn__algorithmsNeedingReview__1",
            };
            try
            {
                Environment.SetEnvironmentVariable(variables[0], "RS256");
                Environment.SetEnvironmentVariable(variables[1], "es384");
                var configuration = new ConfigurationBuilder().AddEnvironmentVariables(prefix).Build();

                var settings = Bind(configuration).WebAuthn;

                Assert.Equal([COSE.Algorithm.RS256, COSE.Algorithm.ES384], settings.CoseAlgorithmsNeedingReview);
            }
            finally
            {
                foreach (var variable in variables)
                {
                    Environment.SetEnvironmentVariable(variable, null);
                }
            }
        }

        /// <summary>
        /// An entry that is not an algorithm name stops startup, so a mistake cannot leave an algorithm unmarked.
        /// Numbers are not accepted, also the number of a known algorithm such as -257 (RS256).
        /// </summary>
        [Theory]
        [InlineData("RS265")]
        [InlineData("-257")]
        [InlineData("-77")]
        [InlineData("")]
        public void AlgorithmsNeedingReview_EntryNotAnAlgorithmName_FailsToBind(string value)
        {
            var exception = Record.Exception(() => Bind("RS256", value));

            var argumentException = Assert.IsType<ArgumentException>(exception?.GetBaseException());
            Assert.Contains($"'{value}'", argumentException.Message);
            Assert.Contains("GlobalSettings:WebAuthn:AlgorithmsNeedingReview", argumentException.Message);
        }

        [Fact]
        public void AlgorithmsNeedingReview_SetNameThatIsNotAnAlgorithm_KeepsPreviousValue()
        {
            var settings = new GlobalSettings.WebAuthnSettings { AlgorithmsNeedingReview = ["RS256"] };

            Assert.Throws<ArgumentException>(() => settings.AlgorithmsNeedingReview = ["ES384", "RS265"]);

            Assert.Equal(new[] { "RS256" }, settings.AlgorithmsNeedingReview);
            Assert.Equal([COSE.Algorithm.RS256], settings.CoseAlgorithmsNeedingReview);
        }

        /// <summary>
        /// A <c>null</c> entry can only come from code that sets the property, and it fails like any other entry
        /// that is not an algorithm name.
        /// </summary>
        [Fact]
        public void AlgorithmsNeedingReview_SetNullEntry_Throws()
        {
            var settings = new GlobalSettings.WebAuthnSettings();

            Assert.Throws<ArgumentException>(() => settings.AlgorithmsNeedingReview = [null!]);
            Assert.Empty(settings.CoseAlgorithmsNeedingReview);
        }

        [Fact]
        public void AlgorithmsNeedingReview_SetNull_IsEmpty()
        {
            var settings = new GlobalSettings.WebAuthnSettings { AlgorithmsNeedingReview = ["RS256"] };

            settings.AlgorithmsNeedingReview = null!;

            Assert.Empty(settings.AlgorithmsNeedingReview);
            Assert.Empty(settings.CoseAlgorithmsNeedingReview);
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
