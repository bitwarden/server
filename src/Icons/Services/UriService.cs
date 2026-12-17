#nullable enable

using System.Net;
using System.Net.Sockets;
using Bit.Core.Utilities;
using Bit.Icons.Extensions;
using Bit.Icons.Models;

namespace Bit.Icons.Services;

public class UriService : IUriService
{
    private readonly Func<string, IPAddress[]> _getHostAddresses;

    public UriService()
        : this(Dns.GetHostAddresses)
    {
    }

    internal UriService(Func<string, IPAddress[]> getHostAddresses)
    {
        _getHostAddresses = getHostAddresses;
    }
    public IconUri GetUri(string inputUri)
    {
        var uri = new Uri(inputUri);
        return new IconUri(uri, DetermineIp(uri));
    }

    public bool TryGetUri(string stringUri, out IconUri? iconUri)
    {
        if (!Uri.TryCreate(stringUri, UriKind.Absolute, out var uri))
        {
            iconUri = null;
            return false;
        }

        return TryGetUri(uri, out iconUri);
    }

    public IconUri GetUri(Uri uri)
    {
        return new IconUri(uri, DetermineIp(uri));
    }

    public bool TryGetUri(Uri uri, out IconUri? iconUri)
    {
        try
        {
            iconUri = GetUri(uri);
            return true;
        }
        catch (Exception)
        {
            iconUri = null;
            return false;
        }
    }

    public IconUri GetRedirect(HttpResponseMessage response, IconUri originalUri)
    {
        if (response.Headers.Location == null)
        {
            throw new Exception("No redirect location found.");
        }

        var redirectUri = DetermineRedirectUri(response.Headers.Location, originalUri);
        return new IconUri(redirectUri, DetermineIp(redirectUri));
    }

    public bool TryGetRedirect(HttpResponseMessage response, IconUri originalUri, out IconUri? iconUri)
    {
        try
        {
            iconUri = GetRedirect(response, originalUri);
            return true;
        }
        catch (Exception)
        {
            iconUri = null;
            return false;
        }
    }

    private static Uri DetermineRedirectUri(Uri responseUri, IconUri originalIconUri)
    {
        if (responseUri.IsAbsoluteUri)
        {
            if (!responseUri.IsHypertext())
            {
                return responseUri.ChangeScheme("https");
            }
            return responseUri;
        }
        else
        {
            return new UriBuilder
            {
                Scheme = originalIconUri.Scheme,
                Host = originalIconUri.Host,
                Path = responseUri.ToString()
            }.Uri;
        }
    }

    private IPAddress DetermineIp(Uri uri)
    {
        if (IPAddress.TryParse(uri.Host, out var ip))
        {
            return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        }

        var addresses = _getHostAddresses(uri.Host);
        return SelectIp(addresses, uri.Host);
    }

    internal static IPAddress SelectIp(IPAddress[] addresses, string host)
    {
        var normalized = addresses
            .Where(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
            .Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a)
            .ToArray();

        if (normalized.Length == 0)
        {
            throw new Exception($"Unable to determine IP for {host}");
        }

        // Fail closed if any resolved address is internal/private (consistent with SsrfProtectionHandler),
        // ensuring dual-stack hosts with an internal record are rejected by IconUri.IsValid.
        var internalIp = normalized.FirstOrDefault(a => a.IsInternal());
        if (internalIp != null)
        {
            return internalIp;
        }

        // Prefer IPv4 for compatibility on IPv4-only networks, falling back to IPv6 for IPv6-only hosts.
        return normalized.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? normalized[0];
    }
}
