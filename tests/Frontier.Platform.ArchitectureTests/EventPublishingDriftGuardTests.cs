using System.Reflection;
using NetArchTest.Rules;

namespace Frontier.Platform.ArchitectureTests;

/// <summary>
/// ADR-E17 drift guard 2, made deterministic: <b>the publisher never dereferences</b>. It projects
/// recorded facts and passes staged refs through; it must not fetch what a ref points to in order
/// to enrich an event, which would move content past the claim-gating boundary by a side door. The
/// structural form of that rule is that the library cannot reach staging storage at all: its
/// reference list is an allow-list (the BCL minus networking, Microsoft.Extensions, the kernel and
/// Serialization, and the three Azure assemblies the Event Grid adapter needs), no type of its own
/// names an HTTP or socket type, and only the adapter names an Azure type. A storage SDK, an
/// <c>HttpClient</c> GET on <c>storage_uri</c>, or a DurableTask reference (the publisher never
/// takes part in orchestration) all fail here.
/// </summary>
public sealed class EventPublishingDriftGuardTests
{
    /// <summary>The non-BCL assemblies the publisher may reference.</summary>
    private static readonly string[] AllowedAssemblies =
    [
        GovernedAssemblies.PlatformAbstractionsName,
        GovernedAssemblies.SerializationName,
        "Azure.Core",
        "Azure.Identity",
        "Azure.Messaging.EventGrid",
    ];

    /// <summary>The BCL namespaces a fetch would need; no publisher type may depend on them.</summary>
    private static readonly string[] NetworkNamespaces = ["System.Net.Http", "System.Net.Sockets", "System.Net.WebSockets", "System.Net.WebClient"];

    [Fact]
    public void EventPublishing_ReferencesOnlyAllowListedAssemblies()
    {
        var referenced = GovernedAssemblies.ReferencedAssemblyNames(GovernedAssemblies.EventPublishingName);

        Assert.All(referenced, name => Assert.True(
            IsAllowedReference(name.Name),
            $"{GovernedAssemblies.EventPublishingName} references {name.Name}: the publisher never dereferences a staged ref and never takes part in orchestration (ADR-E17)."));
    }

    [Fact]
    public void EventPublishingTypes_DependOnNoNetworkingType()
    {
        var result = Types.InAssembly(Assembly.Load(GovernedAssemblies.EventPublishingName))
            .ShouldNot().HaveDependencyOnAny(NetworkNamespaces)
            .GetResult();

        Assert.True(result.IsSuccessful, $"Publisher types must not fetch anything (ADR-E17 drift guard 2). Failing types: {Describe(result.FailingTypeNames)}");
    }

    [Fact]
    public void EventPublishingTypes_OnlyTheAdapterNamesAnAzureType()
    {
        var result = Types.InAssembly(Assembly.Load(GovernedAssemblies.EventPublishingName))
            .ShouldNot().HaveDependencyOn("Azure")
            .GetResult();

        var outsideTheAdapter = (result.FailingTypes ?? []).Select(OutermostType).Where(type => type.Name != "EventGridSender").Distinct();
        Assert.Empty(outsideTheAdapter);
        Assert.Contains((result.FailingTypes ?? []).Select(OutermostType), type => type.Name == "EventGridSender");
    }

    [Fact]
    public void EventPublishing_ReferencesTheKernelThatCarriesTheEnvelope()
    {
        // Anti-vacuity: the assembly under the rule is the real one, and it consumes PayloadRef from
        // the kernel (the ADR-E17 decision 5 promotion), so the reference list read above is live.
        var referenced = GovernedAssemblies.ReferencedAssemblyNames(GovernedAssemblies.EventPublishingName).Select(n => n.Name);

        Assert.Contains(GovernedAssemblies.PlatformAbstractionsName, referenced);
        Assert.Contains("Azure.Messaging.EventGrid", referenced);
    }

    [Theory]
    [InlineData("System.Runtime", true)]
    [InlineData("System.Text.Json", true)]
    [InlineData("netstandard", true)]
    [InlineData("Microsoft.Extensions.Options", true)]
    [InlineData("Azure.Messaging.EventGrid", true)]
    [InlineData("Frontier.Platform.Abstractions", true)]
    [InlineData("System.Net.Http", false)]
    [InlineData("System.Net.Sockets", false)]
    [InlineData("Azure.Storage.Blobs", false)]
    [InlineData("Microsoft.Azure.Cosmos.Client", false)]
    [InlineData("Microsoft.DurableTask.Abstractions", false)]
    [InlineData("AWSSDK.S3", false)]
    [InlineData("Frontier.Platform.Workflow.Model", false)]
    [InlineData(null, false)]
    public void IsAllowedReference_AdmitsOnlyTheAllowList(string? name, bool expected) =>
        Assert.Equal(expected, IsAllowedReference(name));

    private static bool IsAllowedReference(string? name) =>
        name is not null && (IsBclWithoutNetworking(name) || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) || AllowedAssemblies.Contains(name));

    private static bool IsBclWithoutNetworking(string name) =>
        GovernedAssemblies.IsFrameworkAssembly(name) && !name.StartsWith("System.Net.", StringComparison.Ordinal);

    private static Type OutermostType(Type type) => type.DeclaringType is null ? type : OutermostType(type.DeclaringType);

    private static string Describe(IEnumerable<string>? failingTypeNames) =>
        failingTypeNames is null ? "(none)" : string.Join(", ", failingTypeNames);
}
