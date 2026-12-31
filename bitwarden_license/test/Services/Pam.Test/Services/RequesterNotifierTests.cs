using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Platform.Push;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Services;

[SutProviderCustomize]
public class RequesterNotifierTests
{
    [Theory, BitAutoData]
    public async Task NotifyRequesterAsync_PushesToRequester(
        SutProvider<RequesterNotifier> sutProvider, Guid requesterId)
    {
        await sutProvider.Sut.NotifyRequesterAsync(requesterId);

        await sutProvider.GetDependency<IPushNotificationService>().Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(p =>
                p.Type == PushType.RefreshAccessRequest && p.TargetId == requesterId));
    }

    [Theory, BitAutoData]
    public async Task NotifyRequesterAsync_PushFails_DoesNotThrow(
        SutProvider<RequesterNotifier> sutProvider, Guid requesterId)
    {
        sutProvider.GetDependency<IPushNotificationService>()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>())
            .Returns<Task>(_ => throw new InvalidOperationException("QueueNotFound"));

        await sutProvider.Sut.NotifyRequesterAsync(requesterId);
    }
}
