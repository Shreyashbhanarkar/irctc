using RailBook.BuildingBlocks;

namespace RailBook.Booking.Worker;

/// <summary>
/// The booking worker: hold expiry, chart preparation and waiting-queue
/// promotion, on a timer. It shares the booking service's code and database
/// but serves no API, so the jobs scale (and fail) apart from request traffic.
/// Only health endpoints are exposed, for the orchestrator.
/// </summary>
public static class WorkerHost
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults("booking-worker");
        builder.AddBookingCore(consumers: false);
        builder.AddBookingJobs();

        var app = builder.Build();
        app.UseServiceDefaults();
        app.MapDefaultEndpoints();
        await app.RunAsync();
    }
}
