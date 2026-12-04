using System.Runtime.InteropServices;
using Bit.Admin.AdminConsole.Jobs;
using Bit.Admin.Auth.Jobs;
using Bit.Admin.Tools.Jobs;
using Bit.Core.Dirt.Services;
using Bit.Core.Dirt.Services.Implementations;
using Bit.Core.Jobs;
using Bit.Core.Settings;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;

namespace Bit.Admin.Jobs;

public class JobsHostedService : BaseJobsHostedService
{
    public JobsHostedService(
        GlobalSettings globalSettings,
        IServiceProvider serviceProvider,
        ILogger<JobsHostedService> logger,
        ILogger<JobListener> listenerLogger)
        : base(globalSettings, serviceProvider, logger, listenerLogger) { }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        var timeZone = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ?
            TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time") :
            TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        if (_globalSettings.SelfHosted)
        {
            timeZone = TimeZoneInfo.Local;
        }

        var everyTopOfTheHourTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryTopOfTheHourTrigger")
            .StartNow()
            .WithCronSchedule("0 0 * * * ?")
            .Build();
        var everyFiveMinutesTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryFiveMinutesTrigger")
            .StartNow()
            .WithCronSchedule("0 */5 * * * ?")
            .Build();
        var everyFridayAt10pmTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryFridayAt10pmTrigger")
            .StartNow()
            .WithCronSchedule("0 0 22 ? * FRI", x => x.InTimeZone(timeZone))
            .Build();
        var everySaturdayAt430amTrigger = TriggerBuilder.Create()
            .WithIdentity("EverySaturdayAt430amTrigger")
            .StartNow()
            .WithCronSchedule("0 30 4 ? * SAT", x => x.InTimeZone(timeZone))
            .Build();
        var everySaturdayAtMidnightTrigger = TriggerBuilder.Create()
            .WithIdentity("EverySaturdayAtMidnightTrigger")
            .StartNow()
            .WithCronSchedule("0 0 0 ? * SAT", x => x.InTimeZone(timeZone))
            .Build();
        var everySundayAtMidnightTrigger = TriggerBuilder.Create()
            .WithIdentity("EverySundayAtMidnightTrigger")
            .StartNow()
            .WithCronSchedule("0 0 0 ? * SUN", x => x.InTimeZone(timeZone))
            .Build();
        var everyMondayAtMidnightTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryMondayAtMidnightTrigger")
            .StartNow()
            .WithCronSchedule("0 0 0 ? * MON", x => x.InTimeZone(timeZone))
            .Build();
        var everyDayAtMidnightUtc = TriggerBuilder.Create()
            .WithIdentity("EveryDayAtMidnightUtc")
            .StartNow()
            .WithCronSchedule("0 0 0 * * ?")
            .Build();
        var everyFifteenMinutesTrigger = TriggerBuilder.Create()
            .WithIdentity("everyFifteenMinutesTrigger")
            .StartNow()
            .WithCronSchedule("0 */15 * ? * *")
            .Build();
        var everyDayAtTwoAmUtcTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryDayAtTwoAmUtcTrigger")
            .StartNow()
            .WithCronSchedule("0 0 2 ? * * *")
            .Build();
        // Quartz keys triggers by identity, so a trigger instance cannot be shared between jobs:
        // scheduling the second one throws because the key already exists. Every job below has its
        // own instance, hence a dedicated five-minute trigger here rather than reusing the one
        // DeleteSendsJob holds.
        var organizationDeleteTasksTrigger = TriggerBuilder.Create()
            .WithIdentity("OrganizationDeleteTasksTrigger")
            .StartNow()
            .WithCronSchedule("0 */5 * * * ?")
            .Build();
        var everyWeekdayTopOfTheHourTrigger = TriggerBuilder.Create()
            .WithIdentity("EveryWeekdayTopOfTheHourTrigger")
            .StartNow()
            .WithCronSchedule("0 0 * ? * MON-FRI", x => x.InTimeZone(timeZone))
            .Build();
        var expirePartnershipResumeWindowsTrigger = TriggerBuilder.Create()
            .WithIdentity("ExpirePartnershipResumeWindowsTrigger")
            .StartNow()
            .WithCronSchedule("0 30 * * * ?")
            .Build();
        var processPartnershipReconciliationExportsTrigger = TriggerBuilder.Create()
            .WithIdentity("ProcessPartnershipReconciliationExportsTrigger")
            .StartNow()
            .WithCronSchedule("0 * * * * ?")
            .Build();

        var jobs = new List<Tuple<Type, ITrigger>>
        {
            new Tuple<Type, ITrigger>(typeof(DeleteSendsJob), everyFiveMinutesTrigger),
            new Tuple<Type, ITrigger>(typeof(DatabaseExpiredGrantsJob), everyFridayAt10pmTrigger),
            new Tuple<Type, ITrigger>(typeof(DeleteExpiredTwoFactorRememberTokensJob), everySaturdayAt430amTrigger),
            new Tuple<Type, ITrigger>(typeof(DeleteCiphersJob), everyDayAtMidnightUtc),
            new Tuple<Type, ITrigger>(typeof(DatabaseExpiredSponsorshipsJob), everyMondayAtMidnightTrigger),
            new Tuple<Type, ITrigger>(typeof(DeleteAuthRequestsJob), everyFifteenMinutesTrigger),
            new Tuple<Type, ITrigger>(typeof(DeleteUnverifiedOrganizationDomainsJob), everyDayAtTwoAmUtcTrigger),
            new Tuple<Type, ITrigger>(typeof(OrganizationDeleteTasksJob), organizationDeleteTasksTrigger),
            new Tuple<Type, ITrigger>(typeof(SendInviteRemindersJob), everyWeekdayTopOfTheHourTrigger),
        };

        if (!(_globalSettings.SqlServer?.DisableDatabaseMaintenanceJobs ?? false))
        {
            jobs.Add(new Tuple<Type, ITrigger>(typeof(DatabaseUpdateStatisticsJob), everySaturdayAtMidnightTrigger));
            jobs.Add(new Tuple<Type, ITrigger>(typeof(DatabaseRebuildlIndexesJob), everySundayAtMidnightTrigger));
        }

        if (!_globalSettings.SelfHosted)
        {
            jobs.Add(new Tuple<Type, ITrigger>(typeof(AliveJob), everyTopOfTheHourTrigger));
            jobs.Add(new Tuple<Type, ITrigger>(typeof(ExpirePartnershipResumeWindowsJob), expirePartnershipResumeWindowsTrigger));
            jobs.Add(new Tuple<Type, ITrigger>(typeof(ProcessPartnershipReconciliationExportsJob),
                processPartnershipReconciliationExportsTrigger));
        }

        Jobs = jobs;
        await base.StartAsync(cancellationToken);
    }

    public static void AddJobsServices(IServiceCollection services, bool selfHosted)
    {
        if (!selfHosted)
        {
            services.AddTransient<AliveJob>();
            services.AddTransient<ExpirePartnershipResumeWindowsJob>();
            services.AddTransient<ProcessPartnershipReconciliationExportsJob>();
        }
        services.AddTransient<OrganizationDeleteTasksJob>();
        services.TryAddEnumerable(
            ServiceDescriptor.Transient<IOrganizationDeleteTaskHandler, EventsCleanupOrganizationDeleteTaskHandler>());
        services.AddTransient<DatabaseUpdateStatisticsJob>();
        services.AddTransient<DatabaseRebuildlIndexesJob>();
        services.AddTransient<DatabaseExpiredGrantsJob>();
        services.AddTransient<DeleteExpiredTwoFactorRememberTokensJob>();
        services.AddTransient<DatabaseExpiredSponsorshipsJob>();
        services.AddTransient<DeleteSendsJob>();
        services.AddTransient<DeleteCiphersJob>();
        services.AddTransient<DeleteAuthRequestsJob>();
        services.AddTransient<DeleteUnverifiedOrganizationDomainsJob>();
        services.AddTransient<SendInviteRemindersJob>();
    }
}
