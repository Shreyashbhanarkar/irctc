using System.Net;
using System.Net.Http.Json;
using RailBook.BuildingBlocks.WaitingRoom;
using RailBook.WaitingRoom.Queue;

namespace RailBook.WaitingRoom.Tests;

public sealed class QueueTests(WaitingRoomFactory factory) : IClassFixture<WaitingRoomFactory>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<QueueResponse> JoinAsync(Guid user)
    {
        using var client = factory.ClientFor(user);
        var response = await client.PostAsync(new Uri("/api/queue/join", UriKind.Relative), null, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<QueueResponse>(Ct))!;
    }

    private async Task<QueueResponse> MeAsync(Guid user)
    {
        using var client = factory.ClientFor(user);
        return (await client.GetFromJsonAsync<QueueResponse>(new Uri("/api/queue/me", UriKind.Relative), Ct))!;
    }

    private async Task OpenAsync()
    {
        factory.Clock.SetUtcNow(factory.Clock.GetUtcNow().AddMinutes(2)); // 10:00 IST
        await factory.TickAsync();
    }

    [Fact]
    public async Task Room_reports_the_open_window()
    {
        using var client = factory.CreateClient();

        var room = await client.GetFromJsonAsync<RoomResponse>(new Uri("/api/queue", UriKind.Relative), Ct);

        Assert.NotNull(room);
        Assert.True(room.Active);
        Assert.Equal("tatkal-ac", room.Window);
        Assert.Equal(WaitingRoomFactory.AdmitPerSecond, room.AdmitPerSecond);
    }

    [Fact]
    public async Task Outside_a_window_no_queue_is_needed()
    {
        factory.Clock.SetUtcNow(factory.Clock.GetUtcNow().AddHours(3)); // 12:58 IST, after both windows

        var joined = await JoinAsync(Guid.CreateVersion7());

        Assert.Equal(QueueStatus.NotRequired, joined.Status);
    }

    [Fact]
    public async Task Joining_needs_a_signed_in_user()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync(new Uri("/api/queue/join", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Tickets_are_issued_in_arrival_order_and_rejoining_keeps_your_place()
    {
        var (first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7());

        var a = await JoinAsync(first);
        var b = await JoinAsync(second);
        var again = await JoinAsync(first);

        Assert.Equal((1, 2), (a.Ticket, b.Ticket));
        Assert.Equal(1, again.Ticket);
        Assert.Equal(QueueStatus.Waiting, b.Status);
        Assert.Equal(1, b.Ahead);
    }

    [Fact]
    public async Task Nobody_is_admitted_before_the_opening()
    {
        var user = Guid.CreateVersion7();
        await JoinAsync(user);

        await factory.TickAsync();
        var me = await MeAsync(user);

        Assert.Equal(QueueStatus.Waiting, me.Status);
        // ETA covers the two minutes until 10:00.
        Assert.InRange(me.EtaSeconds!.Value, 120, 125);
    }

    [Fact]
    public async Task Admission_lets_K_people_through_per_second_in_ticket_order()
    {
        var users = Enumerable.Range(0, 5).Select(_ => Guid.CreateVersion7()).ToList();
        foreach (var user in users)
        {
            await JoinAsync(user);
        }

        await OpenAsync();
        var afterOne = await Task.WhenAll(users.Select(MeAsync));
        // The same second again changes nothing, whichever replica ticks.
        Assert.Equal(-1, await factory.TickAsync());
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await factory.TickAsync();
        var afterTwo = await Task.WhenAll(users.Select(MeAsync));

        Assert.Equal([true, true, false, false, false], afterOne.Select(r => r.Status == QueueStatus.Admitted));
        Assert.Equal([true, true, true, true, false], afterTwo.Select(r => r.Status == QueueStatus.Admitted));
        Assert.Equal(0, afterTwo[4].Ahead);
    }

    [Fact]
    public async Task Admitted_user_gets_a_pass_bound_to_them_and_the_window()
    {
        var user = Guid.CreateVersion7();
        await JoinAsync(user);
        await OpenAsync();

        var me = await MeAsync(user);

        Assert.Equal(QueueStatus.Admitted, me.Status);
        var now = factory.Clock.GetUtcNow();
        var window = WaitingRoomSchedule.Active(new WaitingRoomOptions(), now)!;
        Assert.True(AdmissionPass.IsValid(WaitingRoomFactory.Secret, me.Pass, user, window.Id, now));
        Assert.False(AdmissionPass.IsValid(WaitingRoomFactory.Secret, me.Pass, Guid.CreateVersion7(), window.Id, now));
        Assert.False(AdmissionPass.IsValid(WaitingRoomFactory.Secret, me.Pass, user, window.Id, me.PassExpiresAt!.Value));
    }

    [Fact]
    public async Task Admission_never_runs_ahead_of_the_queue()
    {
        await OpenAsync(); // empty queue: the watermark must not move
        var late = Guid.CreateVersion7();
        await JoinAsync(late);

        var me = await MeAsync(late);

        Assert.Equal(QueueStatus.Waiting, me.Status);
    }

    [Fact]
    public async Task Status_before_joining_says_so()
    {
        var me = await MeAsync(Guid.CreateVersion7());

        Assert.Equal(QueueStatus.NotJoined, me.Status);
    }
}
