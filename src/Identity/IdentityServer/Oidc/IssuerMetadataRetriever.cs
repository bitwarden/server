using Microsoft.IdentityModel.Protocols;

namespace Bit.Identity.IdentityServer.Oidc;

/// <summary>
/// Fetches the discovery document and JWKS for one issuer. Only the discovery URL and URLs on the issuer's own
/// origin that satisfy <see cref="IssuerUrlRules"/> are requested. Failures throw a generic exception that never
/// carries network or SSRF error detail.
/// </summary>
internal sealed class IssuerMetadataRetriever(
    IHttpClientFactory httpClientFactory,
    string issuerValue,
    Uri issuer,
    Uri discoveryUri,
    IssuerSigningKeyOptions options) : IDocumentRetriever
{
    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        try
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var target) ||
                !IssuerUrlRules.IsAllowed(target) ||
                !(target == discoveryUri || IssuerUrlRules.SameOrigin(target, issuer)))
            {
                throw new IssuerFetchException();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(options.Timeout);

            var client = httpClientFactory.CreateClient(IssuerSigningKeyProvider.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            // Redirects are not followed; anything other than 200 is a failure.
            if (response.StatusCode != System.Net.HttpStatusCode.OK ||
                response.Content.Headers.ContentLength > options.MaxResponseBytes)
            {
                throw new IssuerFetchException();
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + read > options.MaxResponseBytes)
                {
                    throw new IssuerFetchException();
                }
                buffer.Write(chunk, 0, read);
            }

            var document = System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            if (target == discoveryUri)
            {
                // Stop here on a bad discovery document so the JWKS is never requested.
                EnsureDiscoveryAcceptable(document);
            }

            return document;
        }
        catch (IssuerFetchException)
        {
            throw;
        }
        catch (Exception)
        {
            // Swallow the original exception (including SSRF protection errors) so no detail escapes.
            throw new IssuerFetchException();
        }
    }

    private void EnsureDiscoveryAcceptable(string document)
    {
        using var json = System.Text.Json.JsonDocument.Parse(document);
        var root = json.RootElement;
        if (root.ValueKind != System.Text.Json.JsonValueKind.Object ||
            !root.TryGetProperty("issuer", out var iss) || iss.ValueKind != System.Text.Json.JsonValueKind.String ||
            !string.Equals(iss.GetString(), issuerValue, StringComparison.Ordinal) ||
            !root.TryGetProperty("jwks_uri", out var jwks) || jwks.ValueKind != System.Text.Json.JsonValueKind.String ||
            !IssuerUrlRules.TryParse(jwks.GetString(), out var jwksUri) ||
            !IssuerUrlRules.SameOrigin(jwksUri, issuer))
        {
            throw new IssuerFetchException();
        }
    }
}

internal sealed class IssuerFetchException() : Exception("Issuer metadata could not be retrieved.");
