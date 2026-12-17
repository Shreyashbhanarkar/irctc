using Microsoft.Extensions.Options;
using RailBook.BuildingBlocks.Auth;
using RailBook.BuildingBlocks.WaitingRoom;

namespace RailBook.WaitingRoom.Queue;

public static class QueueStatus
{
    public const string NotRequired = "NOT_REQUIRED";
    public const string NotJoined = "NOT_JOINED";
    public const string Waiting = "WAITING";
    public const string Admitted = "ADMITTED";
}

public sealed record RoomResponse(bool Active, string? Window, DateTimeOffset? OpensAt, DateTimeOffset? ClosesAt, DateTimeOffset? NextOpensAt, int AdmitPerSecond);

public sealed record QueueResponse(
    string Status,
    string? Window = null,
    DateTimeOffset? OpensAt = null,
    long? Ticket = null,
    long? Ahead = null,
    long? Joined = null,
    int? EtaSeconds = null,
    int PollAfterSeconds = 5,
    string? Pass = null,
    DateTimeOffset? PassExpiresAt = null);

public static class QueueEndpoints
{
    public static IEndpointRouteBuilder MapQueueEndpoints(this IEndpointRouteBuilder app)
    {
        var queue = app.MapGroup("/api/queue").WithTags("Waiting room");
        queue.MapGet("", Room);
        queue.MapPost("/join", Join).RequireAuthorization();
        queue.MapGet("/me", Me).RequireAuthorization();
        return app;
    }

    private static RoomResponse Room(IOptionsSnapshot<WaitingRoomOptions> options, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(options.Value, now);
        return new RoomResponse(window is not null, window?.Name, window?.OpensAt, window?.ClosesAt,
            WaitingRoomSchedule.NextOpening(options.Value, now), options.Value.AdmitPerSecond);
    }

    private static async Task<QueueResponse> Join(QueueStore store, WaitingRoomMetrics metrics, IOptionsSnapshot<WaitingRoomOptions> options, TimeProvider clock, HttpContext http)
    {
        var now = clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(options.Value, now);
        if (window is null)
        {
            return new QueueResponse(QueueStatus.NotRequired);
        }

        var userId = http.User.UserId();
        metrics.Joined();
        return Describe(await store.JoinAsync(window.Id, userId), window, userId, options.Value, now);
    }

    private static async Task<QueueResponse> Me(QueueStore store, IOptionsSnapshot<WaitingRoomOptions> options, TimeProvider clock, HttpContext http)
    {
        var now = clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(options.Value, now);
        if (window is null)
        {
            return new QueueResponse(QueueStatus.NotRequired);
        }

        var userId = http.User.UserId();
        var ticket = await store.FindAsync(window.Id, userId);
        return ticket is null
            ? new QueueResponse(QueueStatus.NotJoined, window.Name, window.OpensAt)
            : Describe(ticket, window, userId, options.Value, now);
    }

    internal static QueueResponse Describe(QueueTicket ticket, ActiveWindow window, Guid userId, WaitingRoomOptions options, DateTimeOffset now)
    {
        if (ticket.IsAdmitted)
        {
            var expires = now.AddMinutes(options.PassMinutes);
            return new QueueResponse(QueueStatus.Admitted, window.Name, window.OpensAt, ticket.Number, 0, ticket.Issued,
                EtaSeconds: 0, PollAfterSeconds: 60, AdmissionPass.Issue(options.PassSecret, userId, window.Id, expires), expires);
        }

        var perSecond = Math.Max(1, options.AdmitPerSecond);
        var untilOpen = Math.Max(0, (window.OpensAt - now).TotalSeconds);
        var eta = (int)Math.Ceiling(untilOpen + (double)(ticket.Ahead + 1) / perSecond);
        // Close to the front: poll faster so nobody waits on a stale screen.
        var poll = eta <= 10 ? 2 : 5;
        return new QueueResponse(QueueStatus.Waiting, window.Name, window.OpensAt, ticket.Number, ticket.Ahead, ticket.Issued, eta, poll);
    }
}
