using Frontier.Platform.Abstractions;

namespace Frontier.Platform.Workflow.Model.Tests;

/// <summary>
/// ADR-PA56 (the ADR-E17 decision 5 kernel promotion): this assembly's forwards point at the kernel,
/// and a type reference scoped to this assembly — which is what a binary compiled against an older
/// package carries — resolves through them to the kernel type.
/// </summary>
public sealed class EnvelopeForwardingTests
{
    [Fact]
    public void WorkflowModelAssembly_ForwardsBothEnvelopeTypesToTheKernel()
    {
        var forwarded = typeof(WorkflowDefinition).Assembly.GetForwardedTypes();

        Assert.Contains(typeof(TypedPayload), forwarded);
        Assert.Contains(typeof(PayloadRef), forwarded);
    }

    [Theory]
    [InlineData("Frontier.Platform.Workflow.Model.TypedPayload, Frontier.Platform.Workflow.Model")]
    [InlineData("Frontier.Platform.Workflow.Model.PayloadRef, Frontier.Platform.Workflow.Model")]
    [InlineData("Frontier.Platform.Workflow.Model.TypedPayload, Frontier.Platform.Serialization")]
    [InlineData("Frontier.Platform.Workflow.Model.PayloadRef, Frontier.Platform.Serialization")]
    public void TypeReferenceScopedToAnOlderHome_BindsToTheKernelType(string assemblyQualifiedName)
    {
        var bound = Type.GetType(assemblyQualifiedName, throwOnError: true)!;

        Assert.Equal(typeof(IVersionedContract).Assembly, bound.Assembly);
    }
}
