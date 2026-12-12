using System.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RailBook.Messaging;

public static class MessagingExtensions
{
    public const string ConnectionStringName = "RabbitMq";

    /// <summary>
    /// RabbitMQ bus with the EF Core transactional outbox for <typeparamref name="TDb"/>:
    /// messages published while handling a request or a message are stored in
    /// the service's own database in the same transaction, then delivered by a
    /// background relay. Incoming messages pass through an inbox that drops
    /// duplicates. Queues are prefixed with <paramref name="serviceName"/>.
    /// </summary>
    public static IHostApplicationBuilder AddMessaging<TDb>(
        this IHostApplicationBuilder builder, string serviceName, Action<IBusRegistrationConfigurator>? consumers = null)
        where TDb : DbContext
    {
        builder.Services.AddMassTransit(bus =>
        {
            Configure(bus, builder.Configuration, serviceName, consumers);

            bus.AddEntityFrameworkOutbox<TDb>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
                outbox.QueryDelay = TimeSpan.FromSeconds(1);
                outbox.DuplicateDetectionWindow = TimeSpan.FromHours(1);
                // Consumers rely on conditional updates, which READ COMMITTED handles without serialization failures.
                outbox.IsolationLevel = IsolationLevel.ReadCommitted;
            });

            bus.AddConfigureEndpointsCallback((context, _, endpoint) => endpoint.UseEntityFrameworkOutbox<TDb>(context));
        });
        return builder;
    }

    /// <summary>Bus without a database (consumers handle their own idempotency).</summary>
    public static IHostApplicationBuilder AddMessaging(
        this IHostApplicationBuilder builder, string serviceName, Action<IBusRegistrationConfigurator>? consumers = null)
    {
        builder.Services.AddMassTransit(bus => Configure(bus, builder.Configuration, serviceName, consumers));
        return builder;
    }

    /// <summary>Adds the outbox/inbox tables to a service's model.</summary>
    public static ModelBuilder AddMessagingTables(this ModelBuilder modelBuilder)
    {
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
        return modelBuilder;
    }

    private static void Configure(IBusRegistrationConfigurator bus, IConfiguration configuration, string serviceName, Action<IBusRegistrationConfigurator>? consumers)
    {
        bus.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(serviceName, false));
        consumers?.Invoke(bus);

        bus.AddConfigureEndpointsCallback((_, _, endpoint) =>
            endpoint.UseMessageRetry(retry => retry.Exponential(5, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200))));

        bus.UsingRabbitMq((context, rabbit) =>
        {
            var connection = configuration.GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");
            rabbit.Host(new Uri(connection));
            rabbit.ConfigureEndpoints(context);
        });
    }
}
