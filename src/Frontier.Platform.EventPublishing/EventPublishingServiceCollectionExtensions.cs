using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// DI registration for the event publisher (library-boundaries: each library wires its own
/// internals; only the consumer's composition root calls this). Optional to deploy — a host that
/// does not call it runs the bare platform with no outbound events (ADR-E17 decision 1).
/// </summary>
public static class EventPublishingServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="EventPublishingOptions"/> from <c>EventPublishing</c> and validates it at
    /// start, registers <see cref="IRecordedFactSink"/>, and registers the Event Grid adapter as
    /// <see cref="IPlatformEventPublisher"/> unless the consumer has already registered its own.
    /// The consumer must also register its <see cref="IRecordedFactDeadLetter"/>: there is no
    /// default, so a malformed fact can never be skipped without being reported somewhere the
    /// consumer chose, and resolving <see cref="IRecordedFactSink"/> without one fails.
    /// </summary>
    public static IServiceCollection AddFrontierEventPublishing(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<EventPublishingOptions>()
            .Bind(configuration.GetSection(EventPublishingOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EventPublishingOptions>, EventPublishingOptionsValidator>());
        services.TryAddSingleton<IPlatformEventPublisher, EventGridPlatformEventPublisher>();
        services.TryAddSingleton<IEventGridSender>(EventGridSender.Create);

        return services
            .AddSingleton<PlatformEventProjector>()
            .AddSingleton<IRecordedFactSink, RecordedFactSink>();
    }
}
