using RailBook.Booking.Bookings;
using RailBook.Booking.Catalog;
using RailBook.Booking.Data;
using RailBook.Booking.Inventory;
using RailBook.BuildingBlocks.Persistence;
using RailBook.Messaging;

namespace RailBook.Booking;

/// <summary>Everything the booking API and the booking worker share: database, bus, domain services.</summary>
public static class BookingHost
{
    /// <param name="consumers">Whether this process consumes bus messages (the API does; the worker only publishes).</param>
    public static IHostApplicationBuilder AddBookingCore(this IHostApplicationBuilder builder, bool consumers)
    {
        builder.AddServiceDatabase<BookingDb>(BookingDb.Schema);
        builder.AddMessaging<BookingDb>("booking", consumers ? bus => bus.AddConsumer<PaymentSucceededConsumer>() : null);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.Configure<BookingOptions>(builder.Configuration.GetSection(BookingOptions.Section));
        builder.Services.Configure<InventoryOptions>(builder.Configuration.GetSection(InventoryOptions.Section));
        builder.Services.AddScoped<InventoryStore>();
        builder.Services.AddScoped<BookingService>();
        builder.Services.AddSingleton<BookingMetrics>();

        builder.Services.AddHttpClient<ITrainCatalog, CatalogClient>(http =>
            http.BaseAddress = new Uri(builder.Configuration["Services:Catalog"]
                ?? throw new InvalidOperationException("Services:Catalog is not configured.")));

        // Registered everywhere (tests drive them directly); only the worker runs them on a timer.
        builder.Services.AddSingleton<HoldSweeper>();
        builder.Services.AddSingleton<QueueKeeper>();
        return builder;
    }

    /// <summary>The periodic jobs: hold expiry, chart preparation, waiting-queue promotion.</summary>
    public static IHostApplicationBuilder AddBookingJobs(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHostedService(sp => sp.GetRequiredService<HoldSweeper>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<QueueKeeper>());
        return builder;
    }
}
