using System.Text.Json;
using Frontier.Platform.Serialization;
using Frontier.Platform.Workflow.Model;
using Frontier.TestSupport;

namespace Frontier.Platform.Abstractions.Tests.Serialization;

/// <summary>
/// ADR-E17 decision 5, the kernel promotion: <see cref="TypedPayload"/> and <see cref="PayloadRef"/>
/// are compiled into the zero-dependency kernel, keep their full type names, and are forwarded from
/// Serialization (where ADR-PA30 put them) so nothing compiled against an older package breaks.
/// The golden files here are byte-identical copies of the Workflow.Model suite's — the wire never
/// changes for a type move.
/// </summary>
public sealed class EnvelopePromotionTests
{
    [Fact]
    public void TypedPayload_IsCompiledIntoTheKernel() =>
        Assert.Equal(typeof(IVersionedContract).Assembly, typeof(TypedPayload).Assembly);

    [Fact]
    public void PayloadRef_IsCompiledIntoTheKernel() =>
        Assert.Equal(typeof(IVersionedContract).Assembly, typeof(PayloadRef).Assembly);

    [Fact]
    public void SerializationAssembly_ForwardsBothEnvelopeTypesToTheKernel()
    {
        var forwarded = typeof(CanonicalProfile).Assembly.GetForwardedTypes();

        Assert.Contains(typeof(TypedPayload), forwarded);
        Assert.Contains(typeof(PayloadRef), forwarded);
    }

    [Fact]
    public void PayloadRef_SerializesToTheUnchangedGoldenBytes() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(SamplePayloadRef(), "payload_ref.json");

    [Fact]
    public void TypedPayload_SerializesToTheUnchangedGoldenBytes() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(SampleTypedPayloadByRef(), "typed_payload.json");

    /// <summary>The Workflow.Model suite's <c>ContractSamples.PayloadRef</c>, verbatim.</summary>
    private static PayloadRef SamplePayloadRef() => new()
    {
        StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/SUB-001/upload/products.xlsx"),
        ContentHash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
        ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        SizeBytes = 1048576,
    };

    /// <summary>The Workflow.Model suite's <c>ContractSamples.TypedPayloadByRef</c>, verbatim.</summary>
    private static TypedPayload SampleTypedPayloadByRef()
    {
        using var facts = JsonDocument.Parse("""{"row_count":4812,"sheet_count":3}""");

        return new TypedPayload
        {
            SchemaRef = "schemas/record-batch/1.0",
            PayloadRef = new PayloadRef
            {
                StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/SUB-001/extract/rows.json"),
                ContentHash = "b5bb9d8014a0f9b1d61e21e796d78dccdf1352f23cd32812f4850b878ae4944c",
                ContentType = "application/json",
                SizeBytes = 7340032,
            },
            Facts = facts.RootElement.Clone(),
        };
    }
}
