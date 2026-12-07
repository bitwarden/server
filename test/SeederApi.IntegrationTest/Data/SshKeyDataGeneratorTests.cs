using Bit.Seeder.Data.Generators;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class SshKeyDataGeneratorTests
{
    [Fact]
    public void GenerateByIndex_IndicesInOneSlot_ReturnSameKey()
    {
        var key = SshKeyDataGenerator.GenerateByIndex(3);

        Assert.Equal(key, SshKeyDataGenerator.GenerateByIndex(503));
        Assert.Equal(key, SshKeyDataGenerator.GenerateByIndex(-497));
    }

    [Fact]
    public void GenerateByIndex_ParallelCallersOnOneSlot_ReturnSameKey()
    {
        var keys = new SshKeyViewDto[32];

        Parallel.For(0, keys.Length, i => keys[i] = SshKeyDataGenerator.GenerateByIndex(7));

        Assert.Single(keys.Distinct());
    }

    [Fact]
    public void GenerateByIndex_DifferentSlots_ReturnDifferentKeys()
    {
        var first = SshKeyDataGenerator.GenerateByIndex(11);
        var second = SshKeyDataGenerator.GenerateByIndex(12);

        Assert.NotEqual(first.Fingerprint, second.Fingerprint);
        Assert.NotEqual(first.PrivateKey, second.PrivateKey);
    }
}
