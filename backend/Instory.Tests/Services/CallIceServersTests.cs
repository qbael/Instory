using System.Text.Json;
using Instory.API.Models;
using Instory.API.Services.impl;
using Microsoft.Extensions.Options;

namespace Instory.Tests.Services;

public class CallIceServersTests
{
    [Fact]
    public void ConfiguredTurn_IssuesExpiringCredentialsForTheAuthenticatedUser()
    {
        var options = new AudioCallOptions
        {
            StunUrls = ["stun:stun.example.com:3478"],
            TurnUrls = ["turn:turn.example.com:3478?transport=udp", "turns:turn.example.com:5349?transport=tcp"],
            TurnSharedSecret = "test-secret"
        };
        var issuer = new CallIceServers(Options.Create(options), new EpochClock());

        Assert.True(options.IsValid());
        var servers = issuer.ForUser(42);
        Assert.Equal(2, servers.Count);
        Assert.Null(servers[0].Credential);
        Assert.Equal(options.TurnUrls, servers[1].Urls);
        Assert.Equal("7200:42", servers[1].Username);
        Assert.Equal("s2Njkp3h95S5jF6+BVgOumAm1IQ=", servers[1].Credential);
        Assert.NotEqual(servers[1].Credential, issuer.ForUser(43)[1].Credential);
        Assert.DoesNotContain(options.TurnSharedSecret, JsonSerializer.Serialize(servers));
    }

    [Fact]
    public void UnconfiguredTurn_LeavesLocalCallsAvailableAndRejectsIncompleteTurnConfig()
    {
        var local = new AudioCallOptions();
        Assert.True(local.IsValid());
        Assert.Empty(new CallIceServers(Options.Create(local), new EpochClock()).ForUser(42));
        Assert.False(new AudioCallOptions { TurnUrls = ["turn:turn.example.com"] }.IsValid());
        Assert.False(new AudioCallOptions { StunUrls = ["https://example.com"] }.IsValid());
        Assert.False(new AudioCallOptions { StunUrls = ["stun:?transport=udp"] }.IsValid());
        Assert.False(new AudioCallOptions
        {
            TurnUrls = ["turn:user@turn.example.com"],
            TurnSharedSecret = "test-secret"
        }.IsValid());
    }

    private sealed class EpochClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }
}
