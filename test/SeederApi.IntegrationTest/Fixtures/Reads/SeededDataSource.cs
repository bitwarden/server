using System.Text.Json;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.SeederApi.Models.Request;
using Bit.Test.Common.Helpers;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads what the SeederApi host stored, through the host's database context, its services, or POST /query.
/// </summary>
/// <remarks>
/// The SeederApi has no endpoints for most of these rows, so the reads use the host's services directly. A host
/// outside the test process would need endpoints for them.
/// </remarks>
internal sealed class SeededDataSource(IServiceProvider services, Lazy<HttpClient> seedClient)
{
    internal async Task<T> QueryAsync<T>(Func<DatabaseContext, Task<T>> query)
    {
        using var scope = services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<DatabaseContext>());
    }

    internal async Task<T> WithServicesAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        using var scope = services.CreateScope();
        return await read(scope.ServiceProvider);
    }

    internal async Task<TResponse> PostQueryAsync<TResponse>(string template, object arguments)
    {
        var response = await seedClient.Value.PostAsJsonAsync("/query", new QueryRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments, arguments.GetType())
        });
        await Assert.SuccessResponseAsync(response);

        var result = await response.Content.ReadFromJsonAsync<TResponse>();
        Assert.NotNull(result);
        return result;
    }
}
