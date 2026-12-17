using StackExchange.Redis;

namespace RailBook.WaitingRoom.Queue;

/// <summary>Where one user stands in one window's queue.</summary>
public sealed record QueueTicket(long Number, long Admitted, long Issued)
{
    /// <summary>People in front of this ticket who have not been let through yet.</summary>
    public long Ahead => Math.Max(0, Number - Admitted - 1);

    public bool IsAdmitted => Number <= Admitted;
}

/// <summary>
/// FIFO queue in Valkey, O(1) per call. Joining takes the next ticket number
/// (one per account: a second join returns the first ticket). Admission moves a
/// single watermark forward; every ticket at or below it is through. Keys share
/// a hash tag so the scripts stay valid on a clustered Valkey.
/// </summary>
public sealed class QueueStore(IConnectionMultiplexer valkey)
{
    // Keys: 1 seq, 2 tickets hash. Args: 1 user, 2 ttl seconds.
    private static readonly LuaScript JoinScript = LuaScript.Prepare("""
        local t = redis.call('HGET', @tickets, @user)
        if not t then
          t = redis.call('INCR', @seq)
          redis.call('HSET', @tickets, @user, t)
          redis.call('EXPIRE', @tickets, @ttl)
          redis.call('EXPIRE', @seq, @ttl)
        end
        return { tonumber(t), tonumber(redis.call('GET', @admitted) or '0'), tonumber(redis.call('GET', @seq)) }
        """);

    // One admission step per wall-clock second, however many replicas tick.
    private static readonly LuaScript AdmitScript = LuaScript.Prepare("""
        if not redis.call('SET', @tick, '1', 'NX', 'EX', 10) then
          return -1
        end
        local issued = tonumber(redis.call('GET', @seq) or '0')
        local admitted = tonumber(redis.call('GET', @admitted) or '0')
        local next = math.min(admitted + tonumber(@step), issued)
        if next > admitted then
          redis.call('SET', @admitted, next, 'EX', @ttl)
        end
        return next - admitted
        """);

    private static readonly TimeSpan Retention = TimeSpan.FromHours(6);

    private IDatabase Db => valkey.GetDatabase();

    private static string Key(string window, string part) => $"wr:{{{window}}}:{part}";

    public async Task<QueueTicket> JoinAsync(string window, Guid userId)
    {
        var result = (RedisResult[])(await Db.ScriptEvaluateAsync(JoinScript, new
        {
            seq = (RedisKey)Key(window, "seq"),
            tickets = (RedisKey)Key(window, "tickets"),
            admitted = (RedisKey)Key(window, "admitted"),
            user = userId.ToString("N"),
            ttl = (long)Retention.TotalSeconds,
        }))!;
        return new QueueTicket((long)result[0], (long)result[1], (long)result[2]);
    }

    /// <summary>The user's ticket, or null if they have not joined this window.</summary>
    public async Task<QueueTicket?> FindAsync(string window, Guid userId)
    {
        var batch = Db.CreateBatch();
        var ticket = batch.HashGetAsync(Key(window, "tickets"), userId.ToString("N"));
        var admitted = batch.StringGetAsync(Key(window, "admitted"));
        var issued = batch.StringGetAsync(Key(window, "seq"));
        batch.Execute();

        var number = await ticket;
        return number.IsNull ? null : new QueueTicket((long)number, (long?)await admitted ?? 0, (long?)await issued ?? 0);
    }

    /// <summary>Tickets issued and admitted so far in <paramref name="window"/>.</summary>
    public async Task<(long Issued, long Admitted)> CountsAsync(string window)
    {
        var values = await Db.StringGetAsync([Key(window, "seq"), Key(window, "admitted")]);
        return ((long?)values[0] ?? 0, (long?)values[1] ?? 0);
    }

    /// <summary>Lets up to <paramref name="count"/> more people through for second <paramref name="epochSecond"/>. Returns how many moved, or -1 if that second was already handled.</summary>
    public async Task<long> AdmitAsync(string window, long epochSecond, int count) =>
        (long)await Db.ScriptEvaluateAsync(AdmitScript, new
        {
            tick = (RedisKey)Key(window, $"tick:{epochSecond}"),
            seq = (RedisKey)Key(window, "seq"),
            admitted = (RedisKey)Key(window, "admitted"),
            step = count,
            ttl = (long)Retention.TotalSeconds,
        });
}
