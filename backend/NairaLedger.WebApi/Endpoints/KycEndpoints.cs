using NairaLedger.Domain.Enums;
using NairaLedger.Infrastructure.Persistence;

namespace NairaLedger.WebApi.Endpoints;

public static class KycEndpoints
{
    public static void MapKycEndpoints(this WebApplication app)
    {
        var kycGroup = app.MapGroup("/api/v1/kyc")
            .WithTags("KYC");

        kycGroup.MapPost("/submit", [Authorize] async (SubmitKycCommand command, IMediator mediator) =>
        {
            await mediator.Send(command);
            return Results.Ok(new { message = "KYC submitted" });
        })
        .WithSummary("Submit KYC documents")
        .WithDescription("Submits KYC information for the caller's own wallet. The wallet KYC level will be upgraded to Tier1 upon submission.")
        .Produces(200)
        .ProducesProblem(400)
        .ProducesProblem(403)
        .RequireRateLimiting("moderate");

        kycGroup.MapPost("/approve", [Authorize(Roles = "Admin")] async (ApproveKycCommand command, IMediator mediator) =>
        {
            await mediator.Send(command);
            return Results.Ok(new { message = "KYC approved" });
        })
        .WithSummary("Approve KYC (Admin)")
        .WithDescription("Admin endpoint to upgrade a wallet's KYC level. Level can only be increased.")
        .Produces(200)
        .ProducesProblem(403)
        .RequireRateLimiting("strict");

        // C-03: pending KYC exposes PII and must never be anonymous.
        kycGroup.MapGet("/pending", [Authorize(Roles = "Admin")] async (NairaLedgerDbContext db) =>
        {
            var wallets = await db.Wallets
                .Where(w => w.KycLevel == KycLevel.Tier1)
                .Select(w => new {
                    w.Id,
                    w.UserId,
                    Tag = w.Tag != null ? w.Tag.Value : null,
                    w.KycLevel,
                    w.CreatedAt,
                    KycFullName = w.KycFullName,
                    KycIdNumber = w.KycIdNumber,
                    KycIdType = w.KycIdType
                })
                .ToListAsync();
            return Results.Ok(wallets);
        })
        .WithSummary("List pending KYC submissions (Admin)")
        .WithDescription("Returns wallets awaiting KYC review. Restricted to administrators because it contains PII.")
        .Produces(200)
        .ProducesProblem(403);
    }
}
