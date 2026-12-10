using Juple.Application.Notifications;
using Juple.Domain.Notifications;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Persistence.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Juple.Infrastructure.Notifications;

/// <summary>
/// Writes social events into the durable outbox (see ISocialNotificationPublisher): every method is ONE
/// small insert into notifications.NotificationEvents - constant cost whatever the Collection's size;
/// recipients, opt-outs and Push are decided later by NotificationEventStore and the delivery
/// processor. Inside BeginAtomicScopeAsync the insert shares the change's transaction; a repeat of an
/// already recorded event (same DedupKey - e.g. a second reaction change within the coalescing
/// window - see NotificationEventKeys) is simply not recorded again. After the commit, the new events'
/// ids are handed to INotificationSignal - an immediate, non-blocking hand-off to the in-process signal
/// channel; no network call happens on the request's path. Logs never include names, links or ids
/// beyond the notification type.
/// </summary>
public sealed class SocialNotificationPublisher(
    JupleDbContext dbContext,
    TimeProvider timeProvider,
    ILogger<SocialNotificationPublisher> logger,
    INotificationSignal? signal = null) : ISocialNotificationPublisher
{
    private readonly List<long> _unsignaled = [];

    public async Task<INotificationOutboxScope> BeginAtomicScopeAsync(CancellationToken cancellationToken = default) =>
        new OutboxScope(this, await dbContext.Database.BeginOrJoinTransactionAsync(cancellationToken));

    public async Task FlushSignalsAsync(CancellationToken cancellationToken = default)
    {
        if (_unsignaled.Count == 0 || signal is null)
        {
            _unsignaled.Clear();
            return;
        }

        var eventIds = _unsignaled.ToList();
        _unsignaled.Clear();
        // Not the request's token: the change is committed, so the signal is handed off even if the
        // client has just gone away. The hand-off itself never waits (see ChannelNotificationSignal).
        await signal.SignalEventsAsync(eventIds, CancellationToken.None);
    }

    public Task FriendRequestReceivedAsync(long requesterUserId, long recipientUserId, long friendshipId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.FriendRequestReceived, requesterUserId, recipientUserId, null, friendshipId, null, false, null,
            NotificationEventKeys.FriendRequestReceived(friendshipId), Now()), cancellationToken);

    public Task FriendRequestAnsweredAsync(long answererUserId, long requesterUserId, long friendshipId, bool accepted, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            accepted ? NotificationType.FriendRequestAccepted : NotificationType.FriendRequestRejected,
            answererUserId, requesterUserId, null, friendshipId, null, false, null,
            NotificationEventKeys.FriendRequestAnswered(friendshipId, accepted), Now()), cancellationToken);

    /// <summary>
    /// The data-only refresh signal (NotificationType.FriendRequestAnswered - the type that is never shown): the
    /// recipient's open Friends screen reloads its requests. Nothing about the requester is stored beyond the id.
    /// </summary>
    public Task FriendRequestCancelledAsync(long requesterUserId, long recipientUserId, long friendshipId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.FriendRequestAnswered, requesterUserId, recipientUserId, null, friendshipId, null, true, null,
            NotificationEventKeys.FriendRequestCancelled(friendshipId), Now()), cancellationToken);

    public Task SupportInquiryAnsweredAsync(long recipientUserId, long inquiryId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.SupportInquiryAnswered, null, recipientUserId, null, inquiryId, null, true, null,
            NotificationEventKeys.SupportInquiryAnswered(inquiryId), Now()), cancellationToken);

    public Task ModerationNoticeAddedAsync(NotificationType type, long recipientUserId, long noticeId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            type, null, recipientUserId, null, noticeId, null, true, null,
            NotificationEventKeys.ModerationNotice(noticeId), Now()), cancellationToken);

    public Task CollectionInvitationReceivedAsync(long ownerUserId, long invitedUserId, long collectionId, long invitationId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CollectionInvitationReceived, ownerUserId, invitedUserId, collectionId, invitationId, null, false, null,
            NotificationEventKeys.CollectionInvitationReceived(invitationId), Now()), cancellationToken);

    /// <summary>The Owner to tell (the inviter) is looked up when the event is processed.</summary>
    public Task CollectionInvitationAnsweredAsync(long inviteeUserId, long invitationId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CollectionInvitationAnswered, inviteeUserId, null, null, invitationId, null, false, null,
            NotificationEventKeys.CollectionInvitationAnswered(invitationId), Now()), cancellationToken);

    /// <summary>One event per Collection (the ids are the caller's own choice, so bounded); repeats by the same person within the coalescing window are one.</summary>
    public async Task CollectionsChangedAsync(long actorUserId, IReadOnlyCollection<long> collectionIds, CancellationToken cancellationToken = default)
    {
        var nowUtc = Now();
        foreach (var collectionId in collectionIds.Distinct())
        {
            await RecordAsync(new NotificationEvent(
                NotificationType.CollectionContentChanged, actorUserId, null, collectionId, null, null, false, null,
                NotificationEventKeys.CollectionContentChanged(collectionId, actorUserId, nowUtc), nowUtc), cancellationToken);
        }
    }

    /// <summary>One item-wide event; the processor expands it into the Item's shared Collections (an unknown number - never looked up here).</summary>
    public Task ItemCollectionsChangedAsync(long actorUserId, long itemId, CancellationToken cancellationToken = default)
    {
        var nowUtc = Now();
        return RecordAsync(new NotificationEvent(
            NotificationType.CollectionContentChanged, actorUserId, null, null, itemId, null, false, null,
            NotificationEventKeys.ItemCollectionsChanged(itemId, actorUserId, nowUtc), nowUtc), cancellationToken);
    }

    public Task CollectionItemsAddedAsync(long actorUserId, long collectionId, int itemCount, bool hideActor, CancellationToken cancellationToken = default) =>
        itemCount <= 0
            ? Task.CompletedTask
            : RecordAsync(new NotificationEvent(
                NotificationType.CollectionItemsAdded, actorUserId, null, collectionId, null, itemCount, hideActor, null, null, Now()), cancellationToken);

    /// <summary>Exactly a new link by its proposer - except that the approving Owner, who just did it, is not told either.</summary>
    public Task CollectionLinkApprovedAsync(long ownerUserId, long submitterUserId, long collectionId, bool hideActor, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CollectionItemsAdded, submitterUserId, null, collectionId, null, 1, hideActor, ownerUserId, null, Now()), cancellationToken);

    public Task CollectionItemReactionReceivedAsync(long actorUserId, long collectionId, long itemId, CancellationToken cancellationToken = default) =>
        RecordCollaborationAsync(NotificationType.CollectionItemReactionReceived, actorUserId, collectionId, itemId, cancellationToken);

    public Task CollectionItemCommentReceivedAsync(long actorUserId, long collectionId, long itemId, CancellationToken cancellationToken = default) =>
        RecordCollaborationAsync(NotificationType.CollectionItemCommentReceived, actorUserId, collectionId, itemId, cancellationToken);

    public Task CommentReplyReceivedAsync(long actorUserId, long recipientUserId, long collectionId, long itemId, long replyCommentId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CommentReplyReceived, actorUserId, recipientUserId, collectionId, replyCommentId, null, false, null,
            NotificationEventKeys.CommentReply(replyCommentId), Now(), itemId), cancellationToken);

    public Task CommentLikeReceivedAsync(long actorUserId, long recipientUserId, long collectionId, long itemId, long commentId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CommentLikeReceived, actorUserId, recipientUserId, collectionId, commentId, null, false, null,
            NotificationEventKeys.CommentLike(commentId, actorUserId), Now(), itemId), cancellationToken);

    public Task JoinRequestReceivedAsync(long requesterUserId, long ownerUserId, long collectionId, long requestId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.JoinRequestReceived, requesterUserId, ownerUserId, collectionId, requestId, null, false, null,
            NotificationEventKeys.JoinRequest(requestId), Now()), cancellationToken);

    public Task JoinRequestAnsweredAsync(long ownerUserId, long requesterUserId, long collectionId, long requestId, bool approved, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            approved ? NotificationType.JoinRequestApproved : NotificationType.JoinRequestRejected, ownerUserId, requesterUserId, collectionId, requestId, null, true, null,
            NotificationEventKeys.JoinRequestAnswered(requestId, approved), Now()), cancellationToken);

    /// <summary>The proposer is kept on the event only to find the proposal - the Owner's notification never names them.</summary>
    public Task CollectionLinkSubmittedAsync(long submitterUserId, long collectionId, long itemId, CancellationToken cancellationToken = default) =>
        RecordAsync(new NotificationEvent(
            NotificationType.CollectionLinkSubmissionReceived, submitterUserId, null, collectionId, itemId, null, true, null, null, Now()), cancellationToken);

    public Task CollectionLinkSubmissionAnsweredAsync(long submitterUserId, long collectionId, long submissionId, long itemId, bool approved, CancellationToken cancellationToken = default)
    {
        var type = approved ? NotificationType.CollectionLinkSubmissionApproved : NotificationType.CollectionLinkSubmissionRejected;
        return RecordAsync(new NotificationEvent(
            type, null, submitterUserId, collectionId, submissionId, null, true, null,
            NotificationEventKeys.CollectionLinkSubmissionAnswered(submissionId, approved), Now(), itemId), cancellationToken);
    }

    private Task RecordCollaborationAsync(NotificationType type, long actorUserId, long collectionId, long itemId, CancellationToken cancellationToken)
    {
        var nowUtc = Now();
        return RecordAsync(new NotificationEvent(
            type, actorUserId, null, collectionId, itemId, null, false, null,
            NotificationEventKeys.Collaboration(type, collectionId, itemId, actorUserId, nowUtc), nowUtc), cancellationToken);
    }

    private async Task RecordAsync(NotificationEvent notificationEvent, CancellationToken cancellationToken)
    {
        dbContext.NotificationEvents.Add(notificationEvent);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            _unsignaled.Add(notificationEvent.Id);
        }
        catch (DbUpdateException exception) when (SqlServerUniqueConstraintViolationDetector.IsUniqueConstraintViolation(exception))
        {
            // The same event is recorded already (coalesced) - that one is enough. Only this statement
            // failed; the surrounding transaction and the change it carries are unaffected.
            logger.LogDebug("A {NotificationType} event was coalesced into one already recorded.", notificationEvent.Type);
        }
        finally
        {
            dbContext.Entry(notificationEvent).State = EntityState.Detached;
        }

        if (dbContext.Database.CurrentTransaction is null)
        {
            // Recorded outside any scope (committed on its own): signal it right away.
            await FlushSignalsAsync(cancellationToken);
        }
    }

    private DateTimeOffset Now() => timeProvider.GetUtcNow();

    private void DiscardAfterRollback()
    {
        _unsignaled.Clear();
        dbContext.ChangeTracker.Clear();
    }

    private sealed class OutboxScope(SocialNotificationPublisher publisher, StoreTransaction transaction) : INotificationOutboxScope
    {
        private bool _committed;

        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await transaction.CommitAsync(cancellationToken);
            _committed = true;
            if (!transaction.IsJoined)
            {
                // The events now exist - wake the worker. A joined scope leaves this to the owner of the
                // transaction, after ITS commit (FlushSignalsAsync).
                await publisher.FlushSignalsAsync(cancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!_committed && !transaction.IsJoined)
            {
                // Rolled back: none of these events exist, and nothing saved here may stay tracked.
                publisher.DiscardAfterRollback();
            }

            await transaction.DisposeAsync();
        }
    }
}
