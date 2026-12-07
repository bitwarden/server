using Bit.Services.Pam.Governance.Models;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Models;

public class GovernancePagingTests
{
    [Fact]
    public void Slice_MiddlePage_ReportsTheNextOffsetAndTheTotal()
    {
        var page = GovernancePage<int>.Slice(Enumerable.Range(0, 10).ToList(), offset: 2, pageSize: 3);

        Assert.Equal([2, 3, 4], page.Items);
        Assert.Equal(10, page.TotalCount);
        Assert.Equal(5, page.NextOffset);
    }

    [Fact]
    public void Slice_LastPage_HasNoNextOffset()
    {
        var page = GovernancePage<int>.Slice(Enumerable.Range(0, 5).ToList(), offset: 3, pageSize: 10);

        Assert.Equal([3, 4], page.Items);
        Assert.Null(page.NextOffset);
    }

    [Fact]
    public void Slice_PastTheEnd_IsEmpty()
    {
        var page = GovernancePage<int>.Slice([1, 2], offset: 50, pageSize: 10);

        Assert.Empty(page.Items);
        Assert.Null(page.NextOffset);
        Assert.Equal(2, page.TotalCount);
    }

    [Fact]
    public void Token_RoundTrips()
    {
        var token = GovernancePaging.Encode(250);

        Assert.True(GovernancePaging.TryDecode(token, out var offset));
        Assert.Equal(250, offset);
    }

    [Fact]
    public void Encode_NoNextOffset_IsNoToken()
    {
        Assert.Null(GovernancePaging.Encode(null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TryDecode_NoToken_IsTheFirstPage(string? token)
    {
        Assert.True(GovernancePaging.TryDecode(token, out var offset));
        Assert.Equal(0, offset);
    }

    [Theory]
    [InlineData("250")]
    [InlineData("g1.")]
    [InlineData("g1.-1")]
    [InlineData("g1.abc")]
    [InlineData("g2.5")]
    [InlineData("g1.99999999999999")]
    public void TryDecode_ForeignToken_IsRejected(string token)
    {
        Assert.False(GovernancePaging.TryDecode(token, out _));
    }
}
