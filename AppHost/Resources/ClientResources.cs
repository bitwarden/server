using Aspire.Hosting.JavaScript;
using Bit.AppHost.Configuration;

namespace Bit.AppHost.Resources;

/// <summary>
/// Adds the clients repository's apps as npm watch builds that start only on request.
/// </summary>
internal static class ClientResources
{
    private const string _endpointName = "angular-http";

    private const string _watchScript = "build:bit:watch";

    private const string _selfHostWatchScript = "build:bit:selfhost:watch";

    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Adds the root <c>npm ci</c> installer and the web vault, browser extension, desktop and CLI watch builds.
        /// </summary>
        /// <param name="api">The API service the web vault calls.</param>
        /// <param name="group">The dashboard group the client resources nest under.</param>
        internal void ConfigureClients(IResourceBuilder<ProjectResource> api, IResourceBuilder<ResourceGroup> group)
        {
            var settings = builder.Settings;

            builder
                .AddExecutable("clients-install", "npm", $"{settings.ClientsPath}/..", "ci")
                .WithExplicitStart()
                .WithParentRelationship(group);

            var port = builder.GetWebFrontendPort();
            var webScript = settings.SelfHost ? _selfHostWatchScript : _watchScript;
            builder
                .AddBitwardenNpmApp("web-frontend", "web", webScript, group)
                .WithHttpsEndpoint(port, port, _endpointName, isProxied: false)
                .WithUrl(settings.WebFrontend.Url + $":{port}")
                .WithExternalHttpEndpoints()
                .WithReference(api)
                .WaitFor(api);

            builder.AddBitwardenNpmApp("browser-extension", "browser", "build:bit:watch:chrome", group);
            builder.AddBitwardenNpmApp("desktop", "desktop", "electron", group);
            builder.AddBitwardenNpmApp("cli", "cli", _watchScript, group);
        }

        /// <summary>
        /// Returns the web vault's HTTPS port: its configured port, plus one in self-hosted mode.
        /// </summary>
        internal int GetWebFrontendPort()
        {
            var settings = builder.Settings;
            return settings.SelfHost ? settings.WebFrontend.Port + 1 : settings.WebFrontend.Port;
        }

        private IResourceBuilder<JavaScriptAppResource> AddBitwardenNpmApp(string name, string path,
            string scriptName, IResourceBuilder<ResourceGroup> group)
        {
            var app = builder
                .AddJavaScriptApp(name, $"{builder.Settings.ClientsPath}/{path}", scriptName)
                .WithNpm(install: false)
                .WithExplicitStart()
                .WithParentRelationship(group);

            // The clients repo installs only from its root, so drop the per-app installer in favor of clients-install.
            var installer = builder.Resources.OfType<JavaScriptInstallerResource>()
                .SingleOrDefault(r => r.Name == $"{name}-installer");
            if (installer is not null)
            {
                builder.Resources.Remove(installer);
            }

            app.Resource.Annotations.OfType<JavaScriptPackageInstallerAnnotation>().ToList()
                .ForEach(a => app.Resource.Annotations.Remove(a));

            return app;
        }
    }
}
