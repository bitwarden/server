using Bit.AppHost.Configuration;

namespace Bit.AppHost.Resources;

/// <summary>
/// Adds the SeederApi, which seeds scenes over HTTP, from <c>util/SeederApi</c>.
/// </summary>
internal static class SeederApiResource
{
    private const string _resourceName = "seeder-api";

    private const string _projectPath = "../util/SeederApi/SeederApi.csproj";

    private const string _cloudProfile = "SeederApi";

    private const string _selfHostProfile = "SeederApi-SelfHost";

    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Adds the SeederApi on the port its launch profile sets, <c>5047</c>, or <c>5048</c> in self-hosted mode.
        /// </summary>
        /// <param name="secretsSetup">The executable that copies <c>dev/secrets.json</c> into each project's user secrets.</param>
        /// <returns>The resource builder for the SeederApi.</returns>
        internal IResourceBuilder<ProjectResource> ConfigureSeederApi(
            IResourceBuilder<ExecutableResource> secretsSetup) =>
            builder
                .AddProject(_resourceName, _projectPath, options =>
                    options.LaunchProfileName = builder.Settings.SelfHost ? _selfHostProfile : _cloudProfile)
                .WaitForCompletion(secretsSetup)
                .WithExplicitStart();
    }
}
