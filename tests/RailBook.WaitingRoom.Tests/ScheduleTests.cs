using RailBook.BuildingBlocks.Time;
using RailBook.BuildingBlocks.WaitingRoom;

namespace RailBook.WaitingRoom.Tests;

public sealed class ScheduleTests
{
    private static DateTimeOffset Ist(int hour, int minute) =>
        new(new DateTime(2027, 1, 20, hour, minute, 0, DateTimeKind.Unspecified), IndianTime.Offset);

    [Theory]
    [InlineData(9, 54, null)]
    [InlineData(9, 55, "tatkal-ac")]
    [InlineData(10, 29, "tatkal-ac")]
    [InlineData(10, 30, null)]
    [InlineData(10, 55, "tatkal-non-ac")]
    [InlineData(11, 30, null)]
    public void Tatkal_windows_open_five_minutes_early_for_thirty_minutes(int hour, int minute, string? expected)
    {
        var window = WaitingRoomSchedule.Active(new WaitingRoomOptions(), Ist(hour, minute));

        Assert.Equal(expected, window?.Name);
    }

    [Fact]
    public void Window_id_names_the_day_so_each_day_gets_a_fresh_queue()
    {
        var window = WaitingRoomSchedule.Active(new WaitingRoomOptions(), Ist(10, 0));

        Assert.Equal("tatkal-ac:2027-01-20", window?.Id);
        Assert.Equal(Ist(10, 0), window?.OpensAt);
    }

    [Fact]
    public void Always_on_and_disabled_override_the_schedule()
    {
        Assert.Equal(WaitingRoomSchedule.AlwaysOnName, WaitingRoomSchedule.Active(new WaitingRoomOptions { AlwaysOn = true }, Ist(15, 0))?.Name);
        Assert.Null(WaitingRoomSchedule.Active(new WaitingRoomOptions { Enabled = false }, Ist(10, 0)));
    }

    [Fact]
    public void Next_opening_rolls_over_to_tomorrow()
    {
        Assert.Equal(Ist(9, 55), WaitingRoomSchedule.NextOpening(new WaitingRoomOptions(), Ist(8, 0)));
        Assert.Equal(Ist(9, 55).AddDays(1), WaitingRoomSchedule.NextOpening(new WaitingRoomOptions(), Ist(12, 0)));
    }

    [Fact]
    public void Tampered_or_foreign_passes_are_rejected()
    {
        var user = Guid.CreateVersion7();
        var now = Ist(10, 0);
        var pass = AdmissionPass.Issue("secret", user, "tatkal-ac:2027-01-20", now.AddMinutes(10));

        Assert.True(AdmissionPass.IsValid("secret", pass, user, "tatkal-ac:2027-01-20", now));
        Assert.False(AdmissionPass.IsValid("other", pass, user, "tatkal-ac:2027-01-20", now));
        Assert.False(AdmissionPass.IsValid("secret", pass, user, "tatkal-ac:2027-01-21", now));
        Assert.False(AdmissionPass.IsValid("secret", pass[..^2] + "AA", user, "tatkal-ac:2027-01-20", now));
        Assert.False(AdmissionPass.IsValid("secret", "garbage", user, "tatkal-ac:2027-01-20", now));
        Assert.False(AdmissionPass.IsValid("secret", "", user, "tatkal-ac:2027-01-20", now));
    }
}
