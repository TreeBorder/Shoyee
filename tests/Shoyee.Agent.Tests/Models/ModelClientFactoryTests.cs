using Microsoft.Extensions.AI;
using Shoyee.Agent.Models;
using Shoyee.Contracts.Options;
using Xunit;

namespace Shoyee.Agent.Tests.Models;

public sealed class ModelClientFactoryTests
{
    private static readonly ModelEndpoint Endpoint = new(
        "https://api.example.com/v1", "test-model", "SHOYEE_TEST_KEY");

    [Fact]
    public void Create_MissingApiKey_ThrowsWithEnvName()
    {
        var factory = new ModelClientFactory(Profiles(), _ => null);

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateMain());

        Assert.Contains(Endpoint.ApiKeyEnv, error.Message, StringComparison.Ordinal);
        Assert.Contains(Endpoint.ModelId, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_InvalidBaseUrl_Throws()
    {
        var factory = new ModelClientFactory(Profiles(), _ => "key");

        Assert.Throws<ArgumentException>(() => factory.Create(Endpoint with { BaseUrl = "not-a-url" }));
    }

    [Fact]
    public void Create_WithKey_ReturnsChatClient()
    {
        var factory = new ModelClientFactory(Profiles(), _ => "key");

        using var client = factory.CreateMain();

        Assert.NotNull(client);
    }

    [Fact]
    public void CreateVision_WithoutVisionEndpoint_ReturnsNull()
    {
        var factory = new ModelClientFactory(Profiles(), _ => "key");

        Assert.Null(factory.CreateVision());
    }

    [Fact]
    public void CreateMain_WithFallbacks_ReturnsFallbackClient()
    {
        var factory = new ModelClientFactory(Profiles(withFallback: true), _ => "key");

        using var client = factory.CreateMain();

        Assert.IsType<FallbackChatClient>(client);
    }

    [Fact]
    public void CreateMain_FallbackKeyMissing_ThrowsWithFallbackEnvName()
    {
        var factory = new ModelClientFactory(
            Profiles(withFallback: true),
            name => name == "SHOYEE_TEST_FALLBACK_KEY" ? null : "key");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateMain());

        Assert.Contains("SHOYEE_TEST_FALLBACK_KEY", error.Message, StringComparison.Ordinal);
    }

    private static ModelProfiles Profiles(bool withFallback = false)
        => new(
            Endpoint,
            Endpoint with { ModelId = "small" },
            Vision: null,
            Fallbacks: withFallback
                ? [Endpoint with { BaseUrl = "https://api.fallback.com/v1", ModelId = "fallback-model", ApiKeyEnv = "SHOYEE_TEST_FALLBACK_KEY" }]
                : null);
}
