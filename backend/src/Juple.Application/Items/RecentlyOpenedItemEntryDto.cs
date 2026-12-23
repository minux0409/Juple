namespace Juple.Application.Items;

/// <summary>
/// One "최근 본 링크" (Recently opened links) row - the current Title/Url of the Item the user
/// opened, plus when they last opened it. Deliberately minimal: no Memo/Category/Purchase/
/// RepeatPurchase - this list is a quick "open it again" shortcut, not another Item detail view.
/// IsMine / CollectionId: someone else's link (in a Collection the viewer belongs to) is opened in that Collection's read-only view, so the
/// server names ONE Collection through which it is readable right now; both are only about opening it, never about who opened what.
/// PreviewImageUrl (the automatic preview already stored on the Item) and SavedAtUtc only let a card be drawn; they add no new data.
/// </summary>
public sealed record RecentlyOpenedItemEntryDto(
    long ItemId,
    string Url,
    string? Title,
    DateTimeOffset LastOpenedAtUtc,
    string? PreviewImageUrl = null,
    DateTimeOffset? SavedAtUtc = null,
    bool IsMine = true,
    long? CollectionId = null);
