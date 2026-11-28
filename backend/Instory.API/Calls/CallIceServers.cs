using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Instory.API.Calls;

public sealed class AudioCallOptions
{
    public bool VideoEnabled { get; init; }
    public string[] StunUrls { get; init; } = [];
    public string[] TurnUrls { get; init; } = [];
    public string TurnSharedSecret { get; init; } = "";

    public bool IsValid() =>
        StunUrls.All(url => IsIceUrl(url, "stun", "stuns")) &&
        TurnUrls.All(url => IsIceUrl(url, "turn", "turns")) &&
        (TurnUrls.Length == 0 || !string.IsNullOrWhiteSpace(TurnSharedSecret));

    private static bool IsIceUrl(string url, string scheme, string secureScheme)
    {
        // ICE server URLs use an opaque scheme, without // or user info.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != scheme && uri.Scheme != secureScheme))
            return false;

        var endpoint = url[(url.IndexOf(':') + 1)..];
        if (endpoint.Any(char.IsWhiteSpace) || endpoint.IndexOfAny(['/', '\\', '@', '#']) >= 0 ||
            !Uri.TryCreate("http://" + endpoint, UriKind.Absolute, out var server) ||
            server.HostNameType == UriHostNameType.Unknown || server.Port == 0)
            return false;

        return server.Query.Length == 0 ||
            (scheme == "turn" && server.Query is "?transport=udp" or "?transport=tcp");
    }
}

public sealed record CallIceServer(
    IReadOnlyList<string> Urls,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Username = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Credential = null);

public sealed class CallIceServers(IOptions<AudioCallOptions> options, TimeProvider clock)
{
    private static readonly TimeSpan CredentialLifetime = TimeSpan.FromHours(2);

    public IReadOnlyList<CallIceServer> ForUser(int userId)
    {
        var settings = options.Value;
        var servers = new List<CallIceServer>();
        if (settings.StunUrls.Length > 0)
            servers.Add(new(settings.StunUrls));

        if (settings.TurnUrls.Length > 0)
        {
            var expiresAt = (clock.GetUtcNow() + CredentialLifetime).ToUnixTimeSeconds();
            var username = string.Create(CultureInfo.InvariantCulture, $"{expiresAt}:{userId}");
            var password = HMACSHA1.HashData(Encoding.UTF8.GetBytes(settings.TurnSharedSecret),
                Encoding.UTF8.GetBytes(username));
            servers.Add(new(settings.TurnUrls, username, Convert.ToBase64String(password)));
        }

        return servers;
    }
}
