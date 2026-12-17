using Frontier.Platform.Serialization;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.Hitl;

/// <summary>
/// DI registration for the HITL Coordination library (engineering-standards: each
/// library wires its own internals; only Host calls these extensions).
/// </summary>
public static class HitlServiceCollectionExtensions
{
    /// <summary>
    /// Binds and validates <see cref="CosmosOptions"/> (doc 12 §4 "options with teeth"),
    /// and registers the <see cref="CosmosClient"/>, <see cref="IApprovalStore"/>,
    /// <see cref="IApprovalQueryService"/>, <see cref="IApprovalChangeFeed"/>, <see cref="IRollbackPlanner"/>,
    /// and the <see cref="CosmosTopologyCheck"/> boot invariant (doc 12 §6). It also registers a default
    /// <see cref="IEscalationRouteResolver"/> that answers no route (consumer S13.245 D3), only when none is
    /// registered yet: a consumer that configures escalation routing registers its own, before or after this call.
    /// </summary>
    public static IServiceCollection AddFrontierHitl(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CosmosOptions>()
            .Bind(configuration.GetSection("Cosmos"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton<IEscalationRouteResolver, NoEscalationRoute>();

        return services
            .AddSingleton(CreateCosmosClient)
            .AddSingleton<DecidedApprovalQuery>()
            .AddSingleton<IApprovalStore, CosmosApprovalStore>()
            .AddSingleton<IApprovalQueryService, ApprovalQueryService>()
            .AddSingleton<IApprovalChangeFeed, CosmosApprovalChangeFeed>()
            .AddSingleton<IRollbackPlanner, RollbackPlanner>()
            .AddSingleton<IStartupCheck, CosmosTopologyCheck>();
    }

    /// <summary>
    /// Builds the <see cref="CosmosClient"/> wired to the shared <see cref="CanonicalProfile"/>
    /// (canonical-serialization: no other <c>JsonSerializerOptions</c> instance may be
    /// constructed anywhere). <see cref="ConnectionMode.Gateway"/> matches every other
    /// Cosmos client in this codebase and is required by the Linux Cosmos DB emulator,
    /// which does not expose the Direct/TCP port range.
    /// </summary>
    internal static CosmosClient CreateCosmosClient(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<CosmosOptions>>().Value;
        var clientOptions = new CosmosClientOptions
        {
            UseSystemTextJsonSerializerWithOptions = CanonicalProfile.Options,
            ConnectionMode = ConnectionMode.Gateway,
            // The Cosmos emulator uses a self-signed TLS cert that is not in the OS trust
            // store. Bypass validation only for a parsed loopback host (emulator only; S13.349).
            HttpClientFactory = LocalEndpoint.IsLoopback(options.Endpoint)
                ? () => new HttpClient(new HttpClientHandler { CheckCertificateRevocationList = true, ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator })
                : null
        };

        return new CosmosClient(options.Endpoint, options.Key, clientOptions);
    }
}
