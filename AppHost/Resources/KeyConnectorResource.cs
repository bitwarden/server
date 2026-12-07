using Bit.AppHost.Configuration;

namespace Bit.AppHost.Resources;

/// <summary>
/// Adds the Key Connector service from the sibling key-connector repository, when that repository is present.
/// </summary>
internal static class KeyConnectorResource
{
    private const string _endpointName = "http";

    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Adds Key Connector pointed at the local identity service and web vault. Key Connector keeps its
        /// certificate and database settings in its own user secrets.
        /// </summary>
        /// <param name="identity">The identity service that issues the tokens Key Connector validates.</param>
        /// <returns>The resource builder for Key Connector, or <c>null</c> when its project file doesn't exist.</returns>
        internal IResourceBuilder<ProjectResource>? ConfigureKeyConnector(IResourceBuilder<ProjectResource> identity)
        {
            var settings = builder.Settings;
            var projectPath = Path.GetFullPath(settings.KeyConnector.ProjectPath, builder.AppHostDirectory);
            if (!File.Exists(projectPath))
            {
                return null;
            }

            // Hardcoded to localhost for the same reason as the IdP: these URLs must match what the browser uses.
            // Identity issues tokens with a host-only issuer, so the authority port does not affect issuer validation.
            // The web vault URL is Key Connector's only allowed CORS origin, and the web client calls Key Connector
            // from https://localhost, so it does not use WebFrontend:Url.
            var identityUrl = $"http://localhost:{builder.GetMonolithServicePort(MonolithService.Identity)}/";
            var webVaultUrl = $"https://localhost:{builder.GetWebFrontendPort()}/";

            // Skip Key Connector's launchSettings.json: it stores dotnetRunMessages as a string, which Aspire's parser
            // rejects. The endpoint and environment that the launch profile would supply are declared here instead.
            return builder
                .AddProject("key-connector", projectPath, options => options.ExcludeLaunchProfile = true)
                .WithHttpEndpoint(port: settings.KeyConnector.Port, name: _endpointName)
                .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
                .WithEnvironment("keyConnectorSettings__identityServerUri", identityUrl)
                .WithEnvironment("keyConnectorSettings__webVaultUri", webVaultUrl)
                .WaitFor(identity)
                .WithExplicitStart();
        }
    }
}
