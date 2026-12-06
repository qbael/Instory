using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Instory.API.DTOs.ChatDtos;
using Instory.API.Models;
using Microsoft.Extensions.Options;

namespace Instory.API.Services.impl;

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
