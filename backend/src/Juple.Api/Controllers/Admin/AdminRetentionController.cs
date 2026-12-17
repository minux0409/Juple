using System.Globalization;
using Juple.Api.Authentication;
using Juple.Api.Billing;
using Juple.Application.Admin;
using Juple.Application.Retention;
using Juple.Domain.Admin;
using Juple.Domain.Billing;
using Juple.Domain.Retention;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Juple.Api.Controllers.Admin;

/// <summary>
/// Owner only: what the law and the operator keep, what is on hold, what a purge would remove, and the access records. Records
/// cannot be edited or deleted here. Every change, and every look at member data, is audited.
/// </summary>
[ApiController]
[Route("api/v1/admin/retention")]
[Authorize(Policy = AuthorizationPolicies.JupleAdmin)]
[AllowWhenSubscriptionExpired]
public sealed class AdminRetentionController(
    IAdminRecordRetentionStore store,
    IAdminRetentionReadStore reads,
    IAdminAccessLog accessLog,
    TimeProvider timeProvider) : ControllerBase
{
    private const int PageSize = 50;

    /// <summary>Why a kept record's words are opened: it is recorded, and nothing else is a reason to read them.</summary>
    private static readonly string[] Purposes = ["dispute", "legalRequest", "audit", "classification"];

    [HttpGet("status")]
    public Task<IActionResult> GetStatusAsync(
        [FromServices] IRetentionStore retention, [FromServices] RetentionOptions options, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => Ok(new
        {
            apiOperationalPurgeEnabled = options.OperationalPurgeEnabled,
            lastRun = await reads.GetLastRunAsync(cancellationToken),
            periods = new
            {
                generalInquiryYears = options.GeneralInquiryYears,
                disputeInquiryYears = LegalRecord.ComplaintYears,
                contractYears = LegalRecord.ContractYears,
                reportYears = options.ReportYears,
                contentTransferYears = options.ContentTransferYears,
                deletionRecordYears = options.DeletionRecordYears,
                adminAuditYears = options.AdminAuditYears,
                unclassifiedReviewDays = LegalRecord.UnclassifiedReviewDays,
                unclassifiedPriorityDays = LegalRecord.UnclassifiedPriorityDays,
            },
            pendingReviews = await reads.ListPendingReviewsAsync(PageSize, cancellationToken),
            eligible = await retention.CountOperationalEligibleAsync(OperationalPurgeCutoffs.From(options, timeProvider.GetUtcNow()), cancellationToken),
            unclassifiedSubscriptionInquiries = await reads.ListUnclassifiedSubscriptionInquiriesAsync(PageSize, cancellationToken),
        }));

    [HttpGet("records")]
    [AdminDataAccessAudit("pii.legal_records.viewed", "LegalRecord")]
    public Task<IActionResult> ListRecordsAsync(
        [FromQuery] string? category, [FromQuery] string? jupleId, [FromQuery] long? cursor, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => Page(await reads.ListRecordsAsync(category, jupleId, cursor, PageSize, cancellationToken), row => row.Id));

    /// <summary>For a payment question: a Google Play order id, or an App Store (original) transaction id.</summary>
    [HttpGet("purchases")]
    [AdminDataAccessAudit("pii.purchases.looked_up", "StorePurchase")]
    public Task<IActionResult> LookupPurchasesAsync([FromQuery] string? orderNumber, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => string.IsNullOrWhiteSpace(orderNumber) || orderNumber.Length > StorePurchase.MaxOrderReferenceLength
            ? BadRequest(new { code = "invalidOrderNumber" })
            : Ok(new { items = await reads.LookupPurchasesAsync(orderNumber, PageSize, cancellationToken) }));

    [HttpPut("records/{recordId:long}/classification")]
    public Task<IActionResult> ClassifyRecordAsync(long recordId, [FromBody] ClassifyInquiryRequest request, CancellationToken cancellationToken) =>
        OwnerAsync(async admin => request.IsConsumerDispute is not { } dispute
            ? BadRequest(new { code = "classificationRequired" })
            : await store.ClassifyRecordAsync(admin.UserId, recordId, dispute, timeProvider.GetUtcNow(), cancellationToken) switch
            {
                AdminRecordClassification.Done => NoContent(),
                AdminRecordClassification.NotFound => NotFound(),
                AdminRecordClassification.Held => Conflict(new { code = "recordHeld" }),
                _ => Conflict(new { code = "alreadyClassified" }),
            });

    [HttpGet("records/{recordId:long}")]
    public Task<IActionResult> GetRecordAsync(long recordId, [FromQuery] string? purpose, CancellationToken cancellationToken) =>
        OwnerAsync(async admin =>
        {
            if (!Purposes.Contains(purpose))
            {
                return BadRequest(new { code = "purposeRequired" });
            }

            var record = await reads.GetRecordAsync(recordId, cancellationToken);
            if (record is null)
            {
                return NotFound();
            }

            await accessLog.RecordAsync(admin.UserId, "pii.legal_record.viewed", "LegalRecord",
                recordId.ToString(CultureInfo.InvariantCulture), "purpose=" + purpose, cancellationToken);
            return Ok(record);
        });

    [HttpGet("holds")]
    public Task<IActionResult> ListHoldsAsync(
        [FromQuery] bool openOnly, [FromQuery] string? recordType, [FromQuery] long? recordId, [FromQuery] long? cursor, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => Page(await reads.ListHoldsAsync(openOnly, recordType, recordId, cursor, PageSize, cancellationToken), row => row.Id));

    [HttpGet("inquiries/{inquiryId:long}")]
    public Task<IActionResult> GetInquiryAsync(long inquiryId, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => await reads.GetInquiryRetentionAsync(inquiryId, cancellationToken) is { } inquiry ? Ok(inquiry) : NotFound());

    [HttpGet("audit-logs")]
    [AdminDataAccessAudit("audit_logs.viewed", "AdminAuditLog")]
    public Task<IActionResult> ListAuditLogsAsync(
        [FromQuery] string? action, [FromQuery] string? targetType, [FromQuery] long? cursor, CancellationToken cancellationToken) =>
        OwnerAsync(async _ => Page(await reads.ListAuditLogsAsync(action, targetType, cursor, PageSize, cancellationToken), row => row.Id));

    private OkObjectResult Page<T>(IReadOnlyList<T> items, Func<T, long> id) =>
        Ok(new AdminPageResponse<T>(items, items.Count == PageSize ? id(items[^1]).ToString(CultureInfo.InvariantCulture) : null));

    private async Task<IActionResult> OwnerAsync(Func<AdminAccess, Task<IActionResult>> action)
    {
        var admin = AdminRequestContext.GetRequired(HttpContext);
        return admin.Role != AdminRole.Owner
            ? StatusCode(StatusCodes.Status403Forbidden, new { code = "ownerRequired" })
            : await action(admin);
    }

    [HttpPut("inquiries/{inquiryId:long}/classification")]
    public async Task<IActionResult> ClassifyAsync(long inquiryId, [FromBody] ClassifyInquiryRequest request, CancellationToken cancellationToken)
    {
        var admin = AdminRequestContext.GetRequired(HttpContext);
        if (admin.Role != AdminRole.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { code = "ownerRequired" });
        }

        return await store.ClassifyInquiryAsync(admin.UserId, inquiryId, request.IsConsumerDispute, timeProvider.GetUtcNow(), cancellationToken)
            ? NoContent()
            : NotFound();
    }

    [HttpPost("holds")]
    public async Task<IActionResult> PlaceHoldAsync([FromBody] PlaceHoldRequest request, CancellationToken cancellationToken)
    {
        var admin = AdminRequestContext.GetRequired(HttpContext);
        if (admin.Role != AdminRole.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { code = "ownerRequired" });
        }

        var reason = request.Reason?.Trim();
        if (!LegalHold.RecordTypes.Contains(request.RecordType) || request.RecordId <= 0
            || string.IsNullOrEmpty(reason) || reason.Length > LegalHold.MaxReasonLength)
        {
            return BadRequest(new { code = "invalidHold" });
        }

        var id = await store.PlaceHoldAsync(admin.UserId, request.RecordType!, request.RecordId, reason, timeProvider.GetUtcNow(), cancellationToken);
        return Ok(new { id });
    }

    [HttpPost("holds/{holdId:long}/release")]
    public async Task<IActionResult> ReleaseHoldAsync(long holdId, CancellationToken cancellationToken)
    {
        var admin = AdminRequestContext.GetRequired(HttpContext);
        if (admin.Role != AdminRole.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { code = "ownerRequired" });
        }

        return await store.ReleaseHoldAsync(admin.UserId, holdId, timeProvider.GetUtcNow(), cancellationToken) ? NoContent() : NotFound();
    }

    public sealed record ClassifyInquiryRequest(bool? IsConsumerDispute);

    public sealed record PlaceHoldRequest(string? RecordType, long RecordId, string? Reason);
}
