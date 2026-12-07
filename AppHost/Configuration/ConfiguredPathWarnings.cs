using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.AppHost.Configuration;

internal static class ConfiguredPathWarnings
{
    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Logs a warning for <c>ClientsPath</c> and <c>KeyConnector:ProjectPath</c> when the path is missing and either
        /// the developer overrode it or the AppHost runs from a linked worktree. A missing default in a main checkout
        /// is not reported, because the clients and Key Connector repositories are optional.
        /// </summary>
        internal void WarnWhenConfiguredPathsMissing()
        {
            var settings = builder.Settings;
            builder.Eventing.Subscribe<BeforeStartEvent>((e, _) =>
            {
                var logger = e.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Bit.AppHost");
                builder.WarnIfPathMissing(logger, "ClientsPath", settings.ClientsPath, Directory.Exists);
                builder.WarnIfPathMissing(logger, "KeyConnector:ProjectPath", settings.KeyConnector.ProjectPath,
                    File.Exists);
                return Task.CompletedTask;
            });
        }

        private void WarnIfPathMissing(ILogger logger, string key, string configuredPath, Func<string, bool> exists)
        {
            var overridden = builder.IsSettingOverridden(key);
            if (!overridden && !builder.IsLinkedWorktree())
            {
                return;
            }

            var resolved = Path.GetFullPath(configuredPath, builder.AppHostDirectory);
            if (exists(resolved))
            {
                return;
            }

            if (overridden)
            {
                logger.LogWarning(
                    "{Key} is overridden to {Path}, which doesn't exist. Fix the override in user secrets or " +
                    "AppHost/appsettings.local.json, or remove it.",
                    key, resolved);
            }
            else
            {
                logger.LogWarning(
                    "{Key} defaults to {Path}, which doesn't exist from this worktree. Set an absolute path in user " +
                    "secrets (see AppHost/README.md, Git Worktrees).",
                    key, resolved);
            }
        }

        private bool IsSettingOverridden(string key)
        {
            var shipped = new ConfigurationBuilder()
                .AddJsonFile(Path.Combine(builder.AppHostDirectory, "appsettings.json"), optional: true)
                .AddJsonFile(
                    Path.Combine(builder.AppHostDirectory, $"appsettings.{builder.Environment.EnvironmentName}.json"),
                    optional: true)
                .Build();
            return builder.Configuration[key] != shipped[key];
        }

        private bool IsLinkedWorktree() => File.Exists(Path.Combine(builder.AppHostDirectory, "..", ".git"));
    }
}
