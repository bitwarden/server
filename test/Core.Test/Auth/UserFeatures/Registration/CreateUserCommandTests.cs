using Bit.Core.Auth.UserFeatures.Registration.Implementations;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Enums;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Repositories;
using Bit.Test.Common.AutoFixture;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.Registration;

public class CreateUserCommandTests
{
    private const string _normalizedEmail = "test@example.com";

    [Fact]
    public async Task CreateAsync_WithoutRegisterFinishData_CreatesThroughUserManager()
    {
        // Arrange
        var sutProvider = CreateSutProvider();
        var user = new User { Email = "Test@Example.com" };
        sutProvider.GetDependency<UserManager<User>>().CreateAsync(user).Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.CreateAsync(user);

        // Assert
        Assert.Same(IdentityResult.Success, result);
        await sutProvider.GetDependency<UserManager<User>>().Received(1).CreateAsync(user);
    }

    [Fact]
    public async Task CreateAsync_WithV1AccountKeys_CreatesThroughUserManagerWithPassword()
    {
        // Arrange
        var sutProvider = CreateSutProvider();
        var user = new User { Email = "Test@Example.com" };
        var registerFinishData = BuildV1RegisterFinishData();
        sutProvider.GetDependency<UserManager<User>>()
            .CreateAsync(user, registerFinishData.MasterPasswordAuthenticationHash)
            .Returns(IdentityResult.Success);

        // Act
        var result = await sutProvider.Sut.CreateAsync(user, registerFinishData);

        // Assert
        Assert.Same(IdentityResult.Success, result);
        await sutProvider.GetDependency<UserManager<User>>().Received(1)
            .CreateAsync(user, registerFinishData.MasterPasswordAuthenticationHash);
        AssertNoWrites(sutProvider);
    }

    [Fact]
    public async Task CreateAsync_WithV2AccountKeys_CreatesUserAndSignatureKeyPairInOneTransaction()
    {
        // Arrange
        var sutProvider = CreateSutProvider();
        var user = new User { Email = "Test@Example.com", SecurityStamp = "previous-stamp" };
        var registerFinishData = BuildV2RegisterFinishData();
        sutProvider.GetDependency<IPasswordHasher<User>>()
            .HashPassword(user, registerFinishData.MasterPasswordAuthenticationHash)
            .Returns("server-side-hash");
        DatabaseTransactionAction createUserAction = (_, _) => Task.CompletedTask;
        DatabaseTransactionAction setSignatureKeyPairAction = (_, _) => Task.CompletedTask;
        sutProvider.GetDependency<IUserRepository>().CreateUser(user).Returns(createUserAction);
        sutProvider.GetDependency<IUserSignatureKeyPairRepository>()
            .SetUserSignatureKeyPair(Arg.Any<Guid>(), Arg.Any<SignatureKeyPairData>())
            .Returns(setSignatureKeyPairAction);

        // Act
        var result = await sutProvider.Sut.CreateAsync(user, registerFinishData);

        // Assert
        Assert.Same(IdentityResult.Success, result);
        Assert.NotEqual(Guid.Empty, user.Id);
        Assert.Equal(_normalizedEmail, user.Email);

        Assert.Equal("server-side-hash", user.MasterPassword);
        Assert.NotNull(user.SecurityStamp);
        Assert.NotEqual("previous-stamp", user.SecurityStamp);
        Assert.Equal(registerFinishData.MasterKeyWrappedUserKey, user.Key);
        Assert.Equal(registerFinishData.Kdf.KdfType, user.Kdf);
        Assert.Equal(registerFinishData.Kdf.Iterations, user.KdfIterations);
        Assert.Equal(registerFinishData.Kdf.Memory, user.KdfMemory);
        Assert.Equal(registerFinishData.Kdf.Parallelism, user.KdfParallelism);
        Assert.Equal(registerFinishData.Salt, user.MasterPasswordSalt);

        var accountKeys = registerFinishData.UserAccountKeysData;
        Assert.Equal(accountKeys.PublicKeyEncryptionKeyPairData.PublicKey, user.PublicKey);
        Assert.Equal(accountKeys.PublicKeyEncryptionKeyPairData.WrappedPrivateKey, user.PrivateKey);
        Assert.Equal(accountKeys.PublicKeyEncryptionKeyPairData.SignedPublicKey, user.SignedPublicKey);
        Assert.Equal(accountKeys.SecurityStateData!.SecurityState, user.SecurityState);
        Assert.Equal(accountKeys.SecurityStateData.SecurityVersion, user.SecurityVersion);
        Assert.Equal(registerFinishData.UserKeyId!.ToString(), user.UserKeyId);

        sutProvider.GetDependency<IUserSignatureKeyPairRepository>().Received(1)
            .SetUserSignatureKeyPair(user.Id, accountKeys.SignatureKeyPairData!);
        await sutProvider.GetDependency<IUserRepository>().Received(1)
            .ExecuteInTransactionAsync(Arg.Is<IEnumerable<DatabaseTransactionAction>>(actions =>
                actions.SequenceEqual(new[] { createUserAction, setSignatureKeyPairAction })));
        await sutProvider.GetDependency<UserManager<User>>().DidNotReceiveWithAnyArgs()
            .CreateAsync(Arg.Any<User>(), Arg.Any<string>());
    }

    [Fact]
    public async Task CreateAsync_WithV2AccountKeysAndInvalidPassword_ReturnsTheErrorAndDoesNotWrite()
    {
        // Arrange
        var passwordError = new IdentityError { Code = "PasswordTooShort", Description = "Password too short." };
        var passwordValidator = Substitute.For<IPasswordValidator<User>>();
        var sutProvider = CreateSutProvider(passwordValidators: [passwordValidator]);
        var user = new User { Email = "Test@Example.com" };
        var registerFinishData = BuildV2RegisterFinishData();
        passwordValidator.ValidateAsync(sutProvider.GetDependency<UserManager<User>>(), user,
                registerFinishData.MasterPasswordAuthenticationHash)
            .Returns(IdentityResult.Failed(passwordError));

        // Act
        var result = await sutProvider.Sut.CreateAsync(user, registerFinishData);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal([passwordError], result.Errors);
        AssertNoWrites(sutProvider);
    }

    [Fact]
    public async Task CreateAsync_WithV2AccountKeysAndEmailTaken_ReturnsTheErrorAndDoesNotWrite()
    {
        // Arrange
        var duplicateEmailError = new IdentityError { Code = "DuplicateEmail", Description = "Email is taken." };
        var userValidator = Substitute.For<IUserValidator<User>>();
        var sutProvider = CreateSutProvider(userValidators: [userValidator]);
        var user = new User { Email = "Test@Example.com" };
        userValidator.ValidateAsync(sutProvider.GetDependency<UserManager<User>>(), user)
            .Returns(IdentityResult.Failed(duplicateEmailError));

        // Act
        var result = await sutProvider.Sut.CreateAsync(user, BuildV2RegisterFinishData());

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal([duplicateEmailError], result.Errors);
        AssertNoWrites(sutProvider);
    }

    private static SutProvider<CreateUserCommand> CreateSutProvider(
        IUserValidator<User>[]? userValidators = null, IPasswordValidator<User>[]? passwordValidators = null)
    {
        var userManager = Substitute.For<UserManager<User>>(
            Substitute.For<IUserStore<User>>(),
            Substitute.For<IOptions<IdentityOptions>>(),
            Substitute.For<IPasswordHasher<User>>(),
            userValidators ?? [],
            passwordValidators ?? [],
            Substitute.For<ILookupNormalizer>(),
            Substitute.For<IdentityErrorDescriber>(),
            Substitute.For<IServiceProvider>(),
            Substitute.For<ILogger<UserManager<User>>>());
        userManager.NormalizeEmail(Arg.Any<string>())
            .Returns(callInfo => callInfo.Arg<string>().ToLowerInvariant());

        return new SutProvider<CreateUserCommand>()
            .SetDependency(userManager)
            .Create();
    }

    /// <summary>
    /// Asserts that the command wrote nothing through the repositories and did not hash a password.
    /// </summary>
    private static void AssertNoWrites(SutProvider<CreateUserCommand> sutProvider)
    {
        sutProvider.GetDependency<IPasswordHasher<User>>().DidNotReceiveWithAnyArgs().HashPassword(default!, default!);
        sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs().CreateUser(default!);
        sutProvider.GetDependency<IUserSignatureKeyPairRepository>().DidNotReceiveWithAnyArgs()
            .SetUserSignatureKeyPair(default, default!);
        sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs().ExecuteInTransactionAsync(default!);
    }

    private static RegisterFinishData BuildV1RegisterFinishData() => new()
    {
        UserAccountKeysData = new UserAccountKeysData
        {
            PublicKeyEncryptionKeyPairData = new PublicKeyEncryptionKeyPairData("wrapped-private-key", "public-key"),
        },
        Kdf = new KdfSettings { KdfType = KdfType.PBKDF2_SHA256, Iterations = 600_000 },
        MasterKeyWrappedUserKey = "master-key-wrapped-user-key",
        MasterPasswordAuthenticationHash = "master-password-authentication-hash",
        Salt = _normalizedEmail,
    };

    private static RegisterFinishData BuildV2RegisterFinishData() => new()
    {
        UserAccountKeysData = new UserAccountKeysData
        {
            PublicKeyEncryptionKeyPairData =
                new PublicKeyEncryptionKeyPairData("wrapped-private-key", "public-key", "signed-public-key"),
            SignatureKeyPairData = new SignatureKeyPairData(SignatureAlgorithm.Ed25519, "wrapped-signing-key",
                "verifying-key"),
            SecurityStateData = new SecurityStateData { SecurityState = "security-state", SecurityVersion = 2 },
        },
        Kdf = new KdfSettings { KdfType = KdfType.PBKDF2_SHA256, Iterations = 600_000 },
        MasterKeyWrappedUserKey = "master-key-wrapped-user-key",
        MasterPasswordAuthenticationHash = "master-password-authentication-hash",
        Salt = "bWFzdGVyLXBhc3N3b3JkLXNhbHQ=",
        UserKeyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef"),
    };
}
