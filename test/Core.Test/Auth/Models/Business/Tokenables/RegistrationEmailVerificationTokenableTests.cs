using System.Text.Json.Nodes;
using AutoFixture.Xunit2;
using Bit.Core.Tokens;

namespace Bit.Core.Test.Auth.Models.Business.Tokenables;

using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Test.Common.Helpers;
using Xunit;

public class RegistrationEmailVerificationTokenableTests
{
    // Allow a small tolerance for possible execution delays or clock precision to avoid flaky tests.
    private static readonly TimeSpan _timeTolerance = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// Tests the default constructor behavior when passed null/default values.
    /// </summary>
    [Fact]
    public void Constructor_NullEmail_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => RegistrationEmailVerificationTokenTestHelper.Create(null, null, default));
    }

    /// <summary>
    /// Tests the default constructor behavior when passed required values but null values for optional props.
    /// </summary>
    [Theory, AutoData]
    public void Constructor_NullOptionalProps_PropertiesSetToDefault(string email)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, null, default);

        Assert.Equal(email, token.Email);
        Assert.Equal(default, token.Name);
        Assert.Equal(default, token.ReceiveMarketingEmails);
        Assert.False(token.EmailSent);
    }

    /// <summary>
    /// Tests that when a valid inputs are provided to the constructor, the resulting token properties match the user.
    /// </summary>
    [Theory, AutoData]
    public void Constructor_ValidInputs_PropertiesSetFromInputs(string email, string name, bool receiveMarketingEmails, bool emailSent)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails, emailSent);

        Assert.Equal(email, token.Email);
        Assert.Equal(name, token.Name);
        Assert.Equal(receiveMarketingEmails, token.ReceiveMarketingEmails);
        Assert.Equal(emailSent, token.EmailSent);
    }

    /// <summary>
    /// The parameterless constructor exists for deserialization only. It sets no expiration, so a token
    /// built without the factory is already expired.
    /// </summary>
    [Fact]
    public void ParameterlessConstructor_SetsNoExpiration_TokenIsNotValid()
    {
        var token = new RegistrationEmailVerificationTokenable();

        Assert.Equal(default, token.ExpirationDate);
        Assert.False(token.Valid);
    }

    /// <summary>
    /// A token serialized before RegistrationSource existed must read back as null (unknown),
    /// never as Standard.
    /// </summary>
    [Theory, AutoData]
    public void FromToken_PayloadWithoutRegistrationSource_ReadsAsNull(string email, string name)
    {
        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            RegistrationEmailVerificationTokenTestHelper.Create(email, name, emailSent: true).ToToken().ToString())!
            .AsObject();
        Assert.True(payload.Remove(nameof(RegistrationEmailVerificationTokenable.RegistrationSource)));

        var token = Bit.Core.Tokens.Tokenable.FromToken<RegistrationEmailVerificationTokenable>(payload.ToJsonString());

        Assert.Null(token.RegistrationSource);
        Assert.Equal(email, token.Email);
        Assert.True(token.Valid);
    }

    /// <summary>
    /// Every binding property survives serialization, including the registration source.
    /// </summary>
    [Theory]
    [InlineAutoData(RegistrationSource.Standard)]
    [InlineAutoData(RegistrationSource.PremiumIntent)]
    [InlineAutoData(RegistrationSource.PaidPlanTrial)]
    public void ToTokenFromToken_RoundTrip_PreservesAllProperties(RegistrationSource source, string email, string name)
    {
        var original = RegistrationEmailVerificationTokenTestHelper.Create(
            email, name, receiveMarketingEmails: true, emailSent: true, registrationSource: source);

        var token = Bit.Core.Tokens.Tokenable.FromToken<RegistrationEmailVerificationTokenable>(
            original.ToToken().ToString());

        Assert.Equal(email, token.Email);
        Assert.Equal(name, token.Name);
        Assert.True(token.ReceiveMarketingEmails);
        Assert.True(token.EmailSent);
        Assert.Equal(source, token.RegistrationSource);
        // The expiration is serialized to millisecond precision.
        Assert.Equal(original.ExpirationDate, token.ExpirationDate, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// Tests that a custom expiration date is preserved after token initialization.
    /// </summary>
    [Fact]
    public void Constructor_CustomExpirationDate_ExpirationMatchesProvidedValue()
    {
        var customExpiration = DateTime.UtcNow.AddHours(3);
        var token = new RegistrationEmailVerificationTokenable
        {
            ExpirationDate = customExpiration
        };

        Assert.True((customExpiration - token.ExpirationDate).Duration() < _timeTolerance);
    }


    /// <summary>
    /// Tests the validity of a token with a non-matching identifier.
    /// </summary>
    [Theory, AutoData]
    public void Valid_WrongIdentifier_ReturnsFalse(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);
        token.Identifier = "InvalidIdentifier";

        Assert.False(token.Valid);
    }

    /// <summary>
    /// Tests the token validity when the token is initialized with valid inputs.
    /// </summary>
    [Theory, AutoData]
    public void Valid_ValidInputs_ReturnsTrue(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);

        Assert.True(token.Valid);
    }

    /// <summary>
    /// Tests the validity of the token when the token is expired.
    /// </summary>
    [Theory, AutoData]
    public void Valid_ExpiredToken_ReturnsFalse(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);
        token.ExpirationDate = DateTime.UtcNow.AddMinutes(-1);

        Assert.False(token.Valid);
    }

    /// <summary>
    /// TokenIsValid(string) is a data-only check; expiration is the caller's
    /// responsibility via the Valid property (or the static ValidateToken
    /// helper). This documents that contract.
    /// </summary>
    [Theory, AutoData]
    public void TokenIsValid_ExpiredToken_ReturnsTrue(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);
        token.ExpirationDate = DateTime.UtcNow.AddMinutes(-1);

        Assert.True(token.TokenIsValid(email));
    }

    /// <summary>
    /// Tests the token validity when an incorrect email is provided
    /// </summary>
    [Theory, AutoData]
    public void TokenIsValid_WrongEmail_ReturnsFalse(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);

        Assert.False(token.TokenIsValid("wrong@email.com"));
    }


    [Theory]
    [InlineData("user@example.com")]
    [InlineData("USER@Example.COM")]
    public void TokenIsValid_SameEmailIgnoringAsciiCase_ReturnsTrue(string email)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create("user@example.com");

        Assert.True(token.TokenIsValid(email));
    }

    [Theory]
    [InlineData("user@b\uA74Fks.example", "user@books.example")]
    [InlineData("user@be\u1EFBs.example", "user@bells.example")]
    [InlineData("user@exam\u200Bple.com", "user@example.com")]
    [InlineData("user@b\u043E\u043Eks.example", "user@books.example")]
    public void TokenIsValid_NonMatchingUnicodeEmail_ReturnsFalse(string tokenEmail, string email)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(tokenEmail);

        Assert.False(token.TokenIsValid(email));
    }

    /// <summary>
    /// Tests the deserialization of a token to ensure that the expiration date is preserved.
    /// </summary>
    [Theory, AutoData]
    public void FromToken_SerializedToken_PreservesExpirationDate(string email, string name, bool receiveMarketingEmails)
    {
        var expectedDateTime = DateTime.UtcNow.AddHours(-5);
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails);
        token.ExpirationDate = expectedDateTime;

        var result = Tokenable.FromToken<RegistrationEmailVerificationTokenable>(token.ToToken());

        Assert.Equal(expectedDateTime, result.ExpirationDate, precision: _timeTolerance);
    }

    /// <summary>
    /// Tests that EmailSent survives serialization.
    /// </summary>
    [Theory]
    [InlineAutoData(true)]
    [InlineAutoData(false)]
    public void FromToken_SerializedToken_PreservesEmailSent(bool emailSent, string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails, emailSent);

        var result = Tokenable.FromToken<RegistrationEmailVerificationTokenable>(token.ToToken());

        Assert.Equal(emailSent, result.EmailSent);
    }

    // TODO: PM-45479 - Assert false once EmailSent is non-nullable, or delete this test.
    /// <summary>
    /// Tests that a token serialized before EmailSent existed deserializes with EmailSent null.
    /// </summary>
    [Theory, AutoData]
    public void FromToken_TokenWithoutEmailSent_EmailSentIsNull(string email, string name, bool receiveMarketingEmails)
    {
        var token = RegistrationEmailVerificationTokenTestHelper.Create(email, name, receiveMarketingEmails, emailSent: true);
        var json = JsonNode.Parse(token.ToToken().ToString())!.AsObject();
        json.Remove(nameof(RegistrationEmailVerificationTokenable.EmailSent));

        var result = Tokenable.FromToken<RegistrationEmailVerificationTokenable>(json.ToJsonString());

        Assert.Null(result.EmailSent);
    }

    /// <summary>
    /// The default value must not be a known source. Standard is the only source eligible for some
    /// features, so a defaulted value that read as Standard would grant eligibility by accident.
    /// </summary>
    [Fact]
    public void RegistrationSource_DefaultValue_IsNotADefinedSource()
    {
        Assert.False(Enum.IsDefined(default(RegistrationSource)));
        Assert.NotEqual(RegistrationSource.Standard, default(RegistrationSource?).GetValueOrDefault());
    }
}
