namespace Frontier.Platform.ArchitectureTests;

/// <summary>
/// ADR-E17 drift guard 2, made deterministic: <b>the publisher never dereferences</b>. It projects
/// recorded facts and passes staged refs through; it must not fetch what a ref points to in order
/// to enrich an event, which would move content past the claim-gating boundary by a side door. The
/// structural form of that rule is that the library cannot reach staging storage at all — it
/// references no storage SDK, and no type of its own names one.
/// </summary>
public sealed class EventPublishingDriftGuardTests
{
    /// <summary>The storage SDK assembly prefixes a dereference would need.</summary>
    private static readonly string[] StoragePrefixes = ["Azure.Storage.", "Azure.Data.Tables", "Microsoft.Azure.Cosmos"];

    [Fact]
    public void EventPublishing_ReferencesNoStorageSdk()
    {
        var referenced = GovernedAssemblies.ReferencedAssemblyNames(GovernedAssemblies.EventPublishingName);

        Assert.All(referenced, name => Assert.False(
            IsStorageAssembly(name.Name),
            $"{GovernedAssemblies.EventPublishingName} references {name.Name}: the publisher never dereferences a staged ref (ADR-E17 drift guard 2)."));
    }

    [Fact]
    public void EventPublishing_ReferencesTheKernelThatCarriesTheEnvelope()
    {
        // Anti-vacuity: the assembly under the rule is the real one, and it consumes PayloadRef from
        // the kernel (the ADR-E17 decision 5 promotion), so the reference list read above is live.
        var referenced = GovernedAssemblies.ReferencedAssemblyNames(GovernedAssemblies.EventPublishingName).Select(n => n.Name);

        Assert.Contains(GovernedAssemblies.PlatformAbstractionsName, referenced);
    }

    [Theory]
    [InlineData("Azure.Storage.Blobs", true)]
    [InlineData("Microsoft.Azure.Cosmos.Client", true)]
    [InlineData("Azure.Messaging.EventGrid", false)]
    [InlineData(null, false)]
    public void IsStorageAssembly_RecognisesStorageSdks(string? name, bool expected) =>
        Assert.Equal(expected, IsStorageAssembly(name));

    private static bool IsStorageAssembly(string? name) =>
        name is not null && StoragePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
}
