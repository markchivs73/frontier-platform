namespace Frontier.Platform.Serialization;

/// <summary>
/// The boot-check failure for a Cosmos container whose read was refused with a 403 (consumer S13.295, S13.386; doc 15
/// §7, §12). The platform's Audit, Hitl and ModelRoleConfig <c>CosmosTopologyCheck</c>s report a refusal through this
/// helper (each pinned by its own <c>ReadOrRefuseAsync_Forbidden_*</c> tests); the consumer's copies adopt it in their
/// half of S13.386, after the release that ships it. The SDK's own text (principal id, denied action) never reaches a
/// readiness reason. It takes plain values, not the SDK's exception, so this package stays free of the Cosmos SDK
/// (pinned by <c>PlatformReferenceRulesTests.Serialization_DoesNotReferenceTheCosmosSdk</c>).
/// </summary>
public static class CosmosReadRefusal
{
    /// <summary>
    /// The Cosmos substatus for a data-plane RBAC refusal of a metadata read: the SDK's internal
    /// <c>SubStatusCodes.RbacUnauthorizedMetadataRequest</c>, which <c>ReadContainerAsync</c> gets when the identity
    /// holds no data-plane role on the account. A test pins it to the SDK's enum.
    /// </summary>
    public const int RbacUnauthorizedMetadataRequest = 5301;

    /// <summary>
    /// The failure for <paramref name="containerName"/> in <paramref name="database"/>, refused with
    /// <paramref name="subStatusCode"/>. Only the RBAC substatus asserts the missing grant; any other 403 (an IP firewall
    /// or network-perimeter denial, say) reports its substatus and names the role as a hint, so a network block is not
    /// misdiagnosed as a missing role. The SDK's <paramref name="activityId"/>, when it is not blank, ends the message as
    /// a trailing sentence so the refusal can be traced in the account's diagnostics or quoted to Azure support.
    /// </summary>
    public static StartupCheckResult Fail(string containerName, string database, int subStatusCode, string? activityId)
    {
        var reason = subStatusCode == RbacUnauthorizedMetadataRequest
            ? $"Cosmos container '{containerName}' refused the read (403, substatus {subStatusCode}: RBAC permission missing): this identity needs Cosmos DB Built-in Data Contributor on database '{database}' (doc 15 §7, §12)."
            : $"Cosmos container '{containerName}' refused the read (403, substatus {subStatusCode}); if this is an RBAC refusal, this identity needs Cosmos DB Built-in Data Contributor on database '{database}' (doc 15 §7, §12).";
        return StartupCheckResult.Fail(string.IsNullOrWhiteSpace(activityId) ? reason : $"{reason} Cosmos activity id: {activityId}.");
    }
}
