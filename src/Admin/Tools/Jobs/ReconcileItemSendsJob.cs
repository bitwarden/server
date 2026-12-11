using Bit.Core.Jobs;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;
using Quartz;

namespace Bit.Admin.Tools.Jobs;

/// <summary>
/// Backstop for the synchronous item Send reconciliation: re-checks every item Send against its owner's current
/// cipher access, catching any permission change that did not trigger reconciliation directly.
/// </summary>
public class ReconcileItemSendsJob : BaseJob
{
    private readonly IServiceProvider _serviceProvider;

    public ReconcileItemSendsJob(
        IServiceProvider serviceProvider,
        ILogger<ReconcileItemSendsJob> logger)
        : base(logger)
    {
        _serviceProvider = serviceProvider;
    }

    protected async override Task ExecuteJobAsync(IJobExecutionContext context)
    {
        using var scope = _serviceProvider.CreateScope();
        var reconciler = scope.ServiceProvider.GetRequiredService<IItemSendAccessReconciler>();
        await reconciler.ReconcileAllAsync();
    }
}
