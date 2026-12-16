using System.Globalization;
using Frontier.Platform.Serialization;

namespace Frontier.Platform.Audit.Tests;

/// <summary>
/// S13.386: pins <see cref="CosmosReadRefusal.RbacUnauthorizedMetadataRequest"/> to the Cosmos SDK. It lives here, not in
/// the Serialization tests, because Serialization carries no Cosmos SDK and this project already does.
/// </summary>
public sealed class CosmosReadRefusalSdkPinTests
{
    [Fact]
    public void RbacUnauthorizedMetadataRequest_MatchesTheCosmosSdksSubstatus()
    {
        // The SDK keeps its substatus enum internal (Microsoft.Azure.Documents.SubStatusCodes in
        // Microsoft.Azure.Cosmos.Direct), so the constant is pinned to it by reflection: an SDK
        // renumbering fails here rather than silently turning every RBAC 403 into the hedged message.
        var subStatusCodes = Type.GetType("Microsoft.Azure.Documents.SubStatusCodes, Microsoft.Azure.Cosmos.Direct", throwOnError: true)!;

        Assert.Equal(
            CosmosReadRefusal.RbacUnauthorizedMetadataRequest,
            Convert.ToInt32(Enum.Parse(subStatusCodes, "RbacUnauthorizedMetadataRequest"), CultureInfo.InvariantCulture));
    }
}
