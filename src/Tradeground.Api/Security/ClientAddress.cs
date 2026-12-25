using System.Net;
using System.Net.Sockets;

namespace Tradeground.Api.Security;

/// <summary>
/// Works out "who is this client?" for rate limits and per-client caps, from the IP address.
/// </summary>
/// <remarks>
/// <para>
/// The address is the real visitor's, not Azure's proxy's: UseForwardedHeaders (see SecurityHeaders.cs)
/// copies it from X-Forwarded-For before anything here runs.
/// </para>
/// <para>
/// An address is not a person. A whole school shares one address, so every limit that uses this key is
/// sized for a class of 30 or more at once. It is still the best key there is without accounts: it is
/// the one thing a script can't change for free.
/// </para>
/// </remarks>
public static class ClientAddress
{
    /// <summary>The key used when there is no address at all (the in-memory test server has none).</summary>
    public const string Unknown = "unknown";

    public static string KeyFor(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var address = http.Connection.RemoteIpAddress;
        if (address is null)
        {
            return Unknown;
        }

        // "::ffff:203.0.113.7" is just 203.0.113.7 written the IPv6 way; count it as the same client.
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        // Every home or phone on IPv6 is given a whole block of 2^64 addresses (a "/64") and can pick any
        // of them. Limiting single IPv6 addresses would let one script dodge every limit by changing its
        // address, so the limit is on the block: the first 8 bytes, with the rest zeroed.
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
