using Microsoft.EntityFrameworkCore;
using RailBook.BuildingBlocks.Auth;
using RailBook.Payment.Data;
using RailBook.Payment.Gateway;

namespace RailBook.Payment.Endpoints;

public sealed record AdminPayment(Guid Id, string Pnr, decimal Amount, decimal RefundedAmount, string Currency, string Status, string GatewayOrderId, string? TransactionId, string ContactName, string ContactEmail, string? FailureReason, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt);

public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin/payments").WithTags("Admin").RequireAuthorization(RailBookPolicies.Admin);
        admin.MapGet("/", List);
        admin.MapGet("/summary", Summary);
        return app;
    }

    private static async Task<IResult> List(PaymentDb db, string? status, string? q, int? page, int? size, CancellationToken ct)
    {
        var (skip, take) = RailBookPolicies.Page(page, size);
        var query = db.Payments.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            var wanted = status.ToUpperInvariant();
            query = query.Where(p => p.Status == wanted);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(p => p.Pnr == term || p.GatewayOrderId == term || p.TransactionId == term || EF.Functions.ILike(p.ContactEmail, $"%{term}%"));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(p => p.CreatedAt)
            .Skip(skip).Take(take)
            .Select(p => new AdminPayment(p.Id, p.Pnr, p.Amount, p.RefundedAmount, p.Currency, p.Status, p.GatewayOrderId, p.TransactionId, p.ContactName, p.ContactEmail, p.FailureReason, p.CreatedAt, p.PaidAt))
            .ToListAsync(ct);
        return Results.Ok(new { total, items });
    }

    /// <summary>Money in and out, by status, plus which provider is live.</summary>
    private static async Task<IResult> Summary(PaymentDb db, PaymentProvider provider, CancellationToken ct)
    {
        var byStatus = await db.Payments.AsNoTracking()
            .GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);
        var collected = await db.Payments.AsNoTracking().Where(p => p.PaidAt != null).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var refunded = await db.Refunds.AsNoTracking().SumAsync(r => (decimal?)r.Amount, ct) ?? 0;
        return Results.Ok(new { provider = provider.Name, collected, refunded, net = collected - refunded, byStatus });
    }
}
