using System.Globalization;
using Juple.Api.Authentication;
using Juple.Api.Items;
using Juple.Application.Identity;
using Juple.Application.Images;
using Juple.Application.Items;
using Juple.Application.Items.DeleteItem;
using Juple.Application.Items.EmptyItemTrash;
using Juple.Application.Items.GetItemDetail;
using Juple.Application.Items.GetItemHistory;
using Juple.Application.Items.GetItemHistoryByDate;
using Juple.Application.Items.GetItemHistorySections;
using Juple.Application.Items.GetItemTrash;
using Juple.Application.Items.InstagramMetadataCandidate;
using Juple.Application.Items.PermanentlyDeleteItem;
using Juple.Application.Items.RecordItemOpen;
using Juple.Application.Items.RestoreItem;
using Juple.Application.Items.SetItemCoverImage;
using Juple.Application.Items.SetItemPreviewImage;
using Juple.Application.Items.UpdateItemDetails;
using Juple.Application.Users.CurrentUser;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Juple.Api.Controllers;

[ApiController]
[Route("api/v1/items")]
[Authorize(Policy = AuthorizationPolicies.JupleUser)]
[Juple.Api.Billing.RequireWriteAccess]
public sealed class ItemsController(
    IExternalIdentityAccessor externalIdentityAccessor,
    ICurrentJupleUserAccessor currentUserAccessor,
    IDeleteItemService deleteItemService,
    IUpdateItemDetailsService updateItemDetailsService,
    ISetItemPreviewImageService setItemPreviewImageService,
    ISetItemCoverImageService setItemCoverImageService,
    IGetItemDetailService getItemDetailService,
    IGetItemHistoryService getItemHistoryService,
    IGetItemHistoryByDateService getItemHistoryByDateService,
    IRecordItemOpenService recordItemOpenService,
    IGetItemTrashService getItemTrashService,
    IRestoreItemService restoreItemService,
    IPermanentlyDeleteItemService permanentlyDeleteItemService,
    IApplyInstagramMetadataCandidateService applyInstagramMetadataCandidateService,
    IEmptyItemTrashService emptyItemTrashService) : ControllerBase
{
    /// <summary>
    /// All Items the user has ever saved, newest-saved-first. See docs/product-overview.md
    /// "History". Optional fromUtc/toUtc (additive - omitted, the response is unchanged) restrict it
    /// to SavedAtUtc in [fromUtc, toUtc): one History section's window, as given by
    /// GET /api/v1/items/history/sections - same order, cursor and page shape, and a cursor from a
    /// window only ever continues inside that window.
    /// Optional q (2-100 characters after trimming) searches the caller's OWN whole archive instead -
    /// title, link (host / site) or memo contain it - newest first, same cursor/page shape; it cannot
    /// be combined with fromUtc/toUtc, and Trash is never searched.
    /// Optional sort: "time" (the default - newest saved first, unchanged) or "name" - the WHOLE archive A-Z by name
    /// (titled links by title, then title-less ones by site, then links still behind a Collection lock last with no key,
    /// so the order never reveals a hidden title), keyset-paged with its own cursor. It works with q, but not with
    /// fromUtc/toUtc, and a cursor of one sort is not valid for the other.
    /// </summary>
    [HttpGet("history")]
    public async Task<IActionResult> GetHistoryAsync(
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        CancellationToken cancellationToken,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        [FromQuery] string? q = null,
        [FromQuery] string? sort = null)
    {
        var historySort = ItemHistorySort.Time;
        if (sort is not null)
        {
            if (string.Equals(sort, "name", StringComparison.Ordinal))
            {
                historySort = ItemHistorySort.Name;
            }
            else if (!string.Equals(sort, "time", StringComparison.Ordinal))
            {
                return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
                {
                    ["sort"] = ["sort must be \"time\" or \"name\"."],
                }));
            }
        }

        if (historySort == ItemHistorySort.Name && (fromUtc is not null || toUtc is not null))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["sort"] = ["sort=name covers the whole archive and cannot be combined with fromUtc/toUtc."],
            }));
        }

        string? searchTerm = null;
        if (q is not null)
        {
            searchTerm = ItemSearchPattern.Normalize(q);
            if (searchTerm is null || fromUtc is not null || toUtc is not null)
            {
                return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
                {
                    ["q"] = [$"q must be {ItemSearchPattern.MinLength}-{ItemSearchPattern.MaxLength} characters and cannot be combined with fromUtc/toUtc."],
                }));
            }
        }

        if (fromUtc is { } from && toUtc is { } to && to <= from)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["toUtc"] = ["toUtc must be later than fromUtc."],
            }));
        }

        if (!ItemsQueryParameters.TryParseLimit(limit, out var resolvedLimit))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["limit"] = [
                    $"limit must be between {ItemsQueryParameters.MinLimit} and {ItemsQueryParameters.MaxLimit}.",
                ],
            }));
        }

        ItemHistoryPageCursor? typedCursor = null;
        if (cursor is not null && !ItemHistoryPageCursorCodec.TryDecode(cursor, out typedCursor))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["cursor"] = ["cursor is invalid."],
            }));
        }

        // A cursor belongs to the order it was issued for: a name cursor carries its bucket/key, a time cursor does not.
        if (typedCursor is not null && (typedCursor.NameBucket is not null) != (historySort == ItemHistorySort.Name))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["cursor"] = ["cursor does not belong to this sort."],
            }));
        }

        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var page = fromUtc is null && toUtc is null
                ? await getItemHistoryService.GetAsync(currentUser.UserId, typedCursor, resolvedLimit, searchTerm, historySort, cancellationToken)
                : await getItemHistoryService.GetRangeAsync(
                    currentUser.UserId,
                    fromUtc ?? DateTimeOffset.MinValue,
                    toUtc ?? DateTimeOffset.MaxValue,
                    typedCursor,
                    resolvedLimit,
                    cancellationToken);

            return Ok(new ItemHistoryPageResponse(
                page.Items,
                page.NextCursor is { } nextCursor ? ItemHistoryPageCursorCodec.Encode(nextCursor) : null));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    /// <summary>
    /// The History summary: every non-empty section (오늘 / 어제 / 이번 주 / each month, in the user's
    /// stored time zone - see GetItemHistorySectionsService) with its exact link count and the UTC
    /// window its links are read from via GET /api/v1/items/history?fromUtc&amp;toUtc. No link data,
    /// no display text - the app labels sections itself.
    /// </summary>
    /// <summary>
    /// How many History links fall in [fromUtc, toUtc) - the exact total of the window GET history
    /// pages through with the same fromUtc/toUtc (toUtc omitted: open-ended). Home asks for its own
    /// "today" (from the device's local midnight) so its header shows the whole day's count while
    /// the rows arrive a page at a time. Counts only - no link data.
    /// </summary>
    [HttpGet("history/count")]
    public async Task<IActionResult> GetHistoryCountAsync(
        [FromQuery] DateTimeOffset? fromUtc,
        CancellationToken cancellationToken,
        [FromQuery] DateTimeOffset? toUtc = null)
    {
        if (fromUtc is null)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["fromUtc"] = ["fromUtc is required."],
            }));
        }

        if (toUtc is { } to && to <= fromUtc.Value)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["toUtc"] = ["toUtc must be later than fromUtc."],
            }));
        }

        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var count = await getItemHistoryService.CountRangeAsync(
                currentUser.UserId, fromUtc.Value, toUtc ?? DateTimeOffset.MaxValue, cancellationToken);
            return Ok(new ItemHistoryCountResponse(count));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    [HttpGet("history/sections")]
    public async Task<IActionResult> GetHistorySectionsAsync(
        [FromServices] IGetItemHistorySectionsService getItemHistorySectionsService,
        CancellationToken cancellationToken)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var sections = await getItemHistorySectionsService.GetAsync(currentUser.UserId, currentUser.TimeZoneId, cancellationToken);
            return Ok(new ItemHistorySectionsResponse(sections));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    /// <summary>
    /// Items the user saved (SavedAtUtc) on a single local calendar date - powers Home
    /// ("오늘 저장한 링크"). date is required because Home always asks for a specific day; the
    /// local-date-to-UTC-range conversion uses DailyInboxDateRangeCalculator + currentUser.TimeZoneId.
    /// Cursor-paginated with the same limit/cursor conventions and ItemHistoryPageCursorCodec as
    /// GET /api/v1/items/history - a day's worth of Items is unbounded, so this never returns a
    /// whole day in one response.
    /// </summary>
    [HttpGet("history/date")]
    public async Task<IActionResult> GetHistoryByDateAsync(
        [FromQuery] string? date,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        CancellationToken cancellationToken,
        [FromQuery] string? q = null)
    {
        // Optional q (2-100 characters after trimming): the Archive's text search INSIDE this day - the day and the text
        // are two conditions of one bounded, paged query (never a client-side filter of a bigger result).
        string? searchTerm = null;
        if (q is not null)
        {
            searchTerm = ItemSearchPattern.Normalize(q);
            if (searchTerm is null)
            {
                return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
                {
                    ["q"] = [$"q must be {ItemSearchPattern.MinLength}-{ItemSearchPattern.MaxLength} characters."],
                }));
            }
        }

        if (!TryParseDate(date, out var parsedDate))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["date"] = ["date is required and must use the YYYY-MM-DD format."],
            }));
        }

        if (!ItemsQueryParameters.TryParseLimit(limit, out var resolvedLimit))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["limit"] = [
                    $"limit must be between {ItemsQueryParameters.MinLimit} and {ItemsQueryParameters.MaxLimit}.",
                ],
            }));
        }

        ItemHistoryPageCursor? typedCursor = null;
        if (cursor is not null && !ItemHistoryPageCursorCodec.TryDecode(cursor, out typedCursor))
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["cursor"] = ["cursor is invalid."],
            }));
        }

        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var result = await getItemHistoryByDateService.GetAsync(
                currentUser.UserId, currentUser.TimeZoneId, parsedDate, typedCursor, resolvedLimit, searchTerm, cancellationToken);

            return Ok(new ItemHistoryByDateResponse(
                result.Date,
                result.Items,
                result.NextCursor is { } nextCursor ? ItemHistoryPageCursorCodec.Encode(nextCursor) : null));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    /// <summary>
    /// The caller's most-recently-deleted Items (the trash) - size capped server-side to
    /// ItemTrashLimits.ListLimit (the same for every user), never by a client-supplied limit.
    /// </summary>
    [HttpGet("trash")]
    public async Task<IActionResult> GetTrashAsync(CancellationToken cancellationToken)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var items = await getItemTrashService.GetAsync(currentUser.UserId, cancellationToken);

            return Ok(new ItemTrashResponse(items));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    /// <summary>
    /// The caller's own Item. Optional collectionId: the Collection the link is being opened IN (a Home/Archive card gated
    /// by that Collection) - then that Collection's CURRENT gate applies first (its lock for the Owner - no Owner bypass -
    /// or its share password for a member), with the grant from POST collections/{id}/unlock in the
    /// X-Juple-Collection-Unlock header, and the Item must be in that Collection: 403 collectionLocked /
    /// sharePasswordRequired without a valid grant, 404 when the Collection is not the caller's to see or the Item is not
    /// in it. Nothing of the Item is read before that passes. Without collectionId: ownership only, as before.
    /// </summary>
    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetDetailAsync(
        long id,
        [FromServices] IItemCollectionContextGate collectionContextGate,
        CancellationToken cancellationToken,
        [FromQuery] long? collectionId = null,
        [FromHeader(Name = CollectionsController.UnlockTokenHeader)] string? unlockToken = null)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            if (collectionId is { } contextCollectionId)
            {
                await collectionContextGate.RequireAsync(currentUser.UserId, id, contextCollectionId, unlockToken, cancellationToken);
            }

            var details = await getItemDetailService.GetAsync(currentUser.UserId, id, cancellationToken);

            return Ok(new ItemDetailResponse(
                details.Id,
                details.Url,
                details.Title,
                details.Memo,
                details.SavedAtUtc,
                details.RepresentativeImage,
                details.PreviewImageUrl,
                details.CoverImage));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
        catch (ItemNotFoundException)
        {
            return NotFound();
        }
        catch (Juple.Application.Collections.CollectionNotFoundException)
        {
            return NotFound();
        }
        catch (Juple.Application.Collections.CollectionLockedException)
        {
            return Juple.Api.Collections.CollectionProblems.CollectionLocked();
        }
        catch (Juple.Application.Collections.CollectionSharePasswordRequiredException)
        {
            return Juple.Api.Collections.CollectionProblems.SharePasswordRequired();
        }
    }

    /// <summary>Moves the Item to the trash (soft delete) - see DeleteItemService.</summary>
    // Removing your OWN data is never held back by an ended subscription (data rights): it creates nothing; restoring stays gated.
    [Juple.Api.Billing.AllowWhenSubscriptionExpired]
    [HttpDelete("{id:long}")]
    public Task<IActionResult> DeleteAsync(long id, CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => deleteItemService.DeleteAsync(userId, id, cancellationToken),
            cancellationToken);

    /// <summary>Restores a trashed Item back to active. Not-currently-deleted (including never-deleted) is a 404, unlike DELETE's idempotent no-op.</summary>
    [HttpPost("{id:long}/restore")]
    public Task<IActionResult> RestoreAsync(long id, CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => restoreItemService.RestoreAsync(userId, id, cancellationToken),
            cancellationToken);

    /// <summary>Hard-deletes a single trashed Item. An active (not yet soft-deleted) Item is rejected with a 404 - see PermanentlyDeleteItemService.</summary>
    // Removing your OWN data is never held back by an ended subscription (data rights): it creates nothing; restoring stays gated.
    [Juple.Api.Billing.AllowWhenSubscriptionExpired]
    [HttpDelete("{id:long}/permanent")]
    public Task<IActionResult> PermanentlyDeleteAsync(long id, CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => permanentlyDeleteItemService.DeleteAsync(userId, id, cancellationToken),
            cancellationToken);

    /// <summary>Hard-deletes every one of the caller's trashed Items - the whole server-side trash, not just what the capped trash list shows.</summary>
    // Removing your OWN data is never held back by an ended subscription (data rights): it creates nothing; restoring stays gated.
    [Juple.Api.Billing.AllowWhenSubscriptionExpired]
    [HttpDelete("trash")]
    public async Task<IActionResult> EmptyTrashAsync(CancellationToken cancellationToken)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            await emptyItemTrashService.EmptyAsync(currentUser.UserId, cancellationToken);

            return NoContent();
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
    }

    /// <summary>
    /// Records that the user opened this link's original URL (Home's "최근 조회한 링크" / Recently opened
    /// links - see RecentlyOpenedLinksController). The caller's own link, or a link in a Collection they may
    /// read right now (member, no lock / share password, no block): anything else is a 404 and records
    /// nothing. Web calls it as the browser opens the page, mobile after Linking.openURL succeeds - always
    /// best-effort: a failure here must never be surfaced as a failure to open the URL itself.
    /// </summary>
    [Juple.Api.Billing.AllowWhenSubscriptionExpired]
    [HttpPost("{id:long}/open")]
    public Task<IActionResult> RecordOpenAsync(long id, CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => recordItemOpenService.RecordAsync(userId, id, cancellationToken),
            cancellationToken);

    [AllowShareSession]
    [HttpPut("{id:long}/details")]
    public Task<IActionResult> UpdateDetailsAsync(
        long id,
        UpdateItemDetailsRequest request,
        CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => updateItemDetailsService.UpdateAsync(
                userId, id, new UpdateItemDetailsCommand(request.Title, request.Memo), cancellationToken),
            cancellationToken);

    /// <summary>
    /// Sets the auto-extracted link-preview image (see UrlMetadataResult.PreviewImageUrl) - always
    /// a best-effort enrichment call from mobile, never part of Item creation/the title-memo update
    /// above, and never user-uploaded ItemImages (see ItemImagesController).
    /// </summary>
    [AllowShareSession]
    [HttpPut("{id:long}/preview-image")]
    public Task<IActionResult> SetPreviewImageAsync(
        long id,
        SetItemPreviewImageRequest request,
        CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => setItemPreviewImageService.SetAsync(
                userId, id, new SetItemPreviewImageCommand(request.PreviewImageUrl), cancellationToken),
            cancellationToken);

    /// <summary>
    /// Device-fetched Instagram metadata fallback (see ApplyInstagramMetadataCandidateService): the
    /// caller's own device sends raw OpenGraph values it read from the Item's public Instagram page
    /// after the Backend's own fetch got Instagram's login redirect. Validated/normalized server-side
    /// and applied only to still-empty automatic fields; responds with the Item's resulting
    /// title/preview image so the client can show them without a separate refetch.
    /// </summary>
    [HttpPost("{id:long}/instagram-metadata-candidate")]
    public async Task<IActionResult> ApplyInstagramMetadataCandidateAsync(
        long id,
        InstagramMetadataCandidateRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            var result = await applyInstagramMetadataCandidateService.ApplyAsync(
                currentUser.UserId,
                id,
                new InstagramMetadataCandidateCommand(request.OgTitle, request.OgImage, request.OgUrl, request.OgDescription),
                cancellationToken);

            return Ok(new InstagramMetadataCandidateResponse(result.Title, result.PreviewImageUrl, result.Applied));
        }
        catch (InvalidItemDetailsException exception)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [exception.Field] = [exception.Message],
            }));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
        catch (ItemNotFoundException)
        {
            return NotFound();
        }
    }

    /// <summary>
    /// Sets (ImageId non-null) or clears (null) the user's explicit cover image choice - always
    /// one of this same Item's own uploaded ItemImages (see ItemImagesController), never the
    /// metadata PreviewImageUrl above. Immediate persistence, independent of the title/memo Save
    /// above - see SetItemCoverImageService's own remarks.
    /// </summary>
    [HttpPut("{id:long}/cover-image")]
    public Task<IActionResult> SetCoverImageAsync(
        long id,
        SetItemCoverImageRequest request,
        CancellationToken cancellationToken) =>
        TransitionAsync(
            userId => setItemCoverImageService.SetAsync(
                userId, id, new SetItemCoverImageCommand(request.ImageId), cancellationToken),
            cancellationToken);

    private async Task<IActionResult> TransitionAsync(
        Func<long, Task> transition,
        CancellationToken cancellationToken)
    {
        try
        {
            var currentUser = await currentUserAccessor.GetRequiredAsync(
                externalIdentityAccessor.GetRequired(), cancellationToken);
            await transition(currentUser.UserId);
            return NoContent();
        }
        catch (InvalidItemDetailsException exception)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [exception.Field] = [exception.Message],
            }));
        }
        catch (CurrentJupleUserNotFoundException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Juple user bootstrap is required.");
        }
        catch (ItemNotFoundException)
        {
            return NotFound();
        }
        catch (ItemConcurrencyException)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The Item was modified concurrently.");
        }
    }

    /// <summary>date is required here - Home always asks for one specific local date.</summary>
    private static bool TryParseDate(string? value, out DateOnly date)
    {
        if (value is not null && DateOnly.TryParseExact(
            value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            date = parsedDate;
            return true;
        }

        date = default;
        return false;
    }

    public sealed record ItemHistoryPageResponse(IReadOnlyList<ItemHistoryEntryDto> Items, string? NextCursor);

    public sealed record ItemHistorySectionsResponse(IReadOnlyList<ItemHistorySectionDto> Sections);

    public sealed record ItemHistoryCountResponse(int Count);

    public sealed record ItemTrashResponse(IReadOnlyList<ItemTrashEntryDto> Items);

    public sealed record ItemHistoryByDateResponse(
        DateOnly Date,
        IReadOnlyList<ItemHistoryEntryDto> Items,
        string? NextCursor);

    public sealed record UpdateItemDetailsRequest(string? Title, string? Memo);

    public sealed record SetItemPreviewImageRequest(string? PreviewImageUrl);

    public sealed record SetItemCoverImageRequest(long? ImageId);

    public sealed record InstagramMetadataCandidateRequest(
        string? OgTitle,
        string? OgImage,
        string? OgUrl,
        string? OgDescription);

    public sealed record InstagramMetadataCandidateResponse(string? Title, string? PreviewImageUrl, bool Applied);

    public sealed record ItemDetailResponse(
        long Id,
        string Url,
        string? Title,
        string? Memo,
        DateTimeOffset SavedAtUtc,
        RepresentativeImageDto? RepresentativeImage,
        string? PreviewImageUrl,
        RepresentativeImageDto? CoverImage);
}
