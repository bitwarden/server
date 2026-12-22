namespace Bit.AppHost.Resources;

/// <summary>
/// A dashboard row that runs no process; resources attached with <c>WithParentRelationship</c> nest under it.
/// </summary>
internal sealed class ResourceGroup(string name) : Resource(name);

/// <summary>
/// Adds the group rows that organize the dashboard's resource list.
/// </summary>
internal static class ResourceGroups
{
    extension(IDistributedApplicationBuilder builder)
    {
        /// <summary>
        /// Adds a group row. The parent relationship is display-only, so grouping changes no start order or waits.
        /// </summary>
        /// <param name="name">The group's resource name.</param>
        /// <returns>The resource builder for the group.</returns>
        internal IResourceBuilder<ResourceGroup> AddResourceGroup(string name) =>
            builder
                .AddResource(new ResourceGroup(name))
                .WithInitialState(new CustomResourceSnapshot
                {
                    ResourceType = "Group",
                    State = KnownResourceStates.Active,
                    Properties = []
                })
                .ExcludeFromManifest();
    }
}
