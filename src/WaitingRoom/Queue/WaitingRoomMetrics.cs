using System.Diagnostics.Metrics;

namespace RailBook.WaitingRoom.Queue;

/// <summary>
/// Queue health for dashboards. Every replica reports the same queue depth
/// (it lives in Valkey), so dashboards take max() across pods, not sum().
/// </summary>
public sealed class WaitingRoomMetrics
{
    public const string MeterName = "RailBook.WaitingRoom";

    private readonly Counter<long> _joins;
    private readonly Counter<long> _admitted;
    private long _waiting;
    private long _issued;

    public WaitingRoomMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _joins = meter.CreateCounter<long>("railbook.waitingroom.joins", "{request}", "Join requests (a repeat join by the same account returns its first ticket).");
        _admitted = meter.CreateCounter<long>("railbook.waitingroom.admitted", "{user}", "Users let through by the admission ticker.");
        meter.CreateObservableGauge("railbook.waitingroom.waiting", () => Interlocked.Read(ref _waiting), "{user}", "People queued and not yet admitted in the open window.");
        meter.CreateObservableGauge("railbook.waitingroom.issued", () => Interlocked.Read(ref _issued), "{ticket}", "Tickets issued in the open window.");
    }

    public void Joined() => _joins.Add(1);

    public void Admitted(long count)
    {
        if (count > 0)
        {
            _admitted.Add(count);
        }
    }

    public void Depth(long issuedTickets, long admittedTickets)
    {
        Interlocked.Exchange(ref _issued, issuedTickets);
        Interlocked.Exchange(ref _waiting, Math.Max(0, issuedTickets - admittedTickets));
    }
}
