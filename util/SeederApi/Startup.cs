using System.Globalization;
using Bit.Core.Billing.Licenses.Extensions;
using Bit.Core.Billing.Services;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Seeder.Extensions;
using Bit.Seeder.Pipeline;
using Bit.SeederApi.Extensions;
using Bit.SeederApi.Services;
using Bit.SeederApi.Utilities;
using Bit.SharedWeb.Utilities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;

#if !OSS
using Bit.Commercial.Infrastructure.EntityFramework.SecretsManager;
#endif

namespace Bit.SeederApi;

public class Startup
{
    public Startup(IWebHostEnvironment env, IConfiguration configuration)
    {
        CultureInfo.DefaultThreadCurrentCulture = new CultureInfo("en-US");
        Configuration = configuration;
        Environment = env;
    }

    public IConfiguration Configuration { get; private set; }
    public IWebHostEnvironment Environment { get; set; }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddOptions();

        var globalSettings = services.AddGlobalSettingsServices(Configuration, Environment);

        services.AddCustomDataProtectionServices(Environment, globalSettings);

        services.AddDistributedCache(globalSettings);

        services.AddTokenizers();
        services.AddDatabaseRepositories(globalSettings);
#if !OSS
        services.AddSecretsManagerEfRepositories();
#endif
        services.AddTestPlayIdTracking(globalSettings);
        services.AddManglerService(globalSettings);

        services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();

        services.AddScoped<IPasswordHasher<Core.Entities.User>, PasswordHasher<Core.Entities.User>>();

        services.AddLicenseServices();
        services.TryAddSingleton<IMailService, NoopMailService>();
        services.AddPush(globalSettings);
        services.AddStripeBilling(globalSettings);
        services.AddAttachmentStorageService(globalSettings);
        services.TryAddSingleton<ILicensingService, LicensingService>();
        services.TryAddSingleton<Func<ILicensingService>>(sp => sp.GetRequiredService<ILicensingService>);

        services.AddSeederApiServices();
        services.AddScenes();
        services.AddQueries();

        services.Configure<SeederSettings>(Configuration.GetSection("seederSettings"));

        services.AddAuthentication(BasicAuthenticationOptions.DefaultScheme)
            .AddScheme<BasicAuthenticationOptions, BasicAuthenticationHandler>(
                BasicAuthenticationOptions.DefaultScheme, null);

        services.AddAuthorization();

        services.AddControllers();

        Jobs.JobsHostedService.AddJobsServices(services);
        services.AddHostedService<Jobs.JobsHostedService>();
        services.AddHostedService<SshKeyPoolFillService>();
    }

    public void Configure(
        IApplicationBuilder app,
        IWebHostEnvironment env,
        IHostApplicationLifetime appLifetime,
        GlobalSettings globalSettings)
    {
        if (env.IsProduction())
        {
            throw new InvalidOperationException(
                "SeederApi cannot be run in production environments. This service is intended for test data generation only.");
        }

        if (globalSettings.TestPlayIdTrackingEnabled)
        {
            app.UseMiddleware<PlayIdMiddleware>();
        }

        if (!env.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");
        }

        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllerRoute(name: "default", pattern: "{controller=Seed}/{action=Index}/{id?}");
            endpoints.MapVersionEndpoint();
        });
    }
}
