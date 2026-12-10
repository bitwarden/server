using System.Reflection;
using Bit.Api.AdminConsole.Models.Request;
using Bit.Core.Utilities;
using Xunit;

namespace Bit.Api.Test.Utilities;

public class UnsignedSharedKeyLengthTests
{
    private const int _maxLength = 10000;

    // Every [UnsignedSharedKey] property in Api and Core, e.g. OrganizationUserAcceptRequestModel.ResetPasswordKey.
    public static TheoryData<string> Properties()
    {
        var data = new TheoryData<string>();
        var assemblies = new[] { typeof(UnsignedSharedKeyAttribute).Assembly, typeof(AdminAuthRequestUpdateRequestModel).Assembly };
        var properties = assemblies
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(p => p.GetCustomAttribute<UnsignedSharedKeyAttribute>() != null);

        foreach (var property in properties)
        {
            data.Add($"{property.DeclaringType!.AssemblyQualifiedName}|{property.Name}");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Properties))]
    public void UnsignedSharedKey_HasMaxLength(string property)
    {
        var parts = property.Split('|');
        var info = Type.GetType(parts[0])!.GetProperty(parts[1])!;

        var length = info.GetCustomAttribute<EncryptedStringLengthAttribute>();

        Assert.NotNull(length);
        Assert.Equal(_maxLength, length.MaximumLength);
    }

    [Fact]
    public void Properties_FindsAnnotatedFields()
    {
        Assert.True(Properties().Count() > 1);
    }
}
