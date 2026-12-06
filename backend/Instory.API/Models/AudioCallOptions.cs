namespace Instory.API.Models;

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
