import { useCallback, useEffect, useRef } from 'react';
import { AppState } from 'react-native';
import { useTranslation } from 'react-i18next';
import { getInitialNotification, getMessaging, onMessage, onNotificationOpenedApp } from '@react-native-firebase/messaging';
import { useAuthenticatedApi } from '../api/useAuthenticatedApi';
import { useAuth } from '../auth/AuthContext';
import { navigationRef } from '../navigation/navigationRef';
import { bannerFromRemoteMessage, notificationBannerQueue } from '../notifications/bannerQueue';
import { dropRetractedSubmissionBanners } from '../notifications/retractedBanners';
import { refreshUnreadCount, refreshUnreadCountIfStale, resetNotificationState, UNREAD_POLL_INTERVAL_MS } from '../notifications/notificationState';
import { notificationIdOf } from '../notifications/notificationTarget';
import { openNotification } from '../notifications/openNotification';
import {
  consumeInitialApnsMessage,
  isApnsPlatform,
  subscribeApnsForegroundMessages,
  subscribeApnsOpenedMessages,
  type PushMessage,
} from './apnsPush';
import { isFcmPlatform } from './fcmPlatform';
import { emitSocialPushEvent, parseSocialPushEvent } from './pushEvents';
import { consumePendingPushTarget, setPendingPushTarget } from './pendingPushTarget';
import { useTermsCleared } from '../safety/termsGate';

/** A tapped Push's data payload as it arrives (untyped, possibly stale or malformed). */
export type PushTapPayload = Readonly<Record<string, unknown>>;

/** How many recent taps are remembered so one tap reported twice (initial + opened) opens once. */
const RECENT_TAP_LIMIT = 20;

/**
 * The signed-in screens exist (RootStack renders them only after auth + bootstrap, and a moment
 * later) - navigationRef.isReady() alone only means the container mounted.
 */
function isSignedInNavigatorReady(): boolean {
  return navigationRef.isReady() && (navigationRef.getRootState()?.routeNames ?? []).includes('MainTabs');
}

/**
 * Wires FCM to the app, mounted once near the root:
 *  - a Push received in the foreground refreshes what is on screen (see useLiveRefresh), re-reads the
 *    bell's count and - when it has visible text - shows the in-app banner (the OS shows nothing for
 *    it then: Android hands a foreground message to onMessage only, and iOS presents nothing because
 *    no foreground presentation options are configured - so the person never sees both);
 *  - a tap from any state (foreground, background, terminated) opens it through openNotification,
 *    the same path as the banner and the Inbox. A tap that arrives before it is safe to navigate
 *    (cold start, still bootstrapping, signed out) waits in pendingPushTarget and runs once - after
 *    sign-in too; the lookup then drops it if it belongs to a different account.
 */
export function usePushMessageHandling(): void {
  const { isAuthenticated, userBootstrapStatus } = useAuth();
  const { i18n } = useTranslation();
  const request = useAuthenticatedApi();
  // Nothing is read for a member who has not accepted the current Terms: the server would only refuse it (403) every minute.
  const isTermsCleared = useTermsCleared();
  const isReady = isAuthenticated && userBootstrapStatus === 'ready' && isTermsCleared;
  const isReadyRef = useRef(isReady);
  isReadyRef.current = isReady;
  const localeRef = useRef(i18n.language);
  localeRef.current = i18n.language;
  const recentTapsRef = useRef<string[]>([]);

  const tryConsumePendingTarget = useCallback(() => {
    if (!isReadyRef.current || !isSignedInNavigatorReady()) {
      return;
    }
    const payload = consumePendingPushTarget();
    if (!payload) {
      return;
    }
    openNotification(
      { notificationId: notificationIdOf(payload), legacyData: payload },
      { request, locale: localeRef.current },
    ).catch(() => undefined);
  }, [request]);

  const handleTap = useCallback(
    (remoteMessage: { readonly messageId?: string; readonly data?: PushTapPayload } | null | undefined) => {
      const payload = remoteMessage?.data;
      if (!payload) {
        return;
      }
      const notificationId = notificationIdOf(payload);
      const key = notificationId !== null ? `n:${notificationId}` : remoteMessage?.messageId ? `m:${remoteMessage.messageId}` : null;
      if (key !== null) {
        if (recentTapsRef.current.includes(key)) {
          return;
        }
        recentTapsRef.current = [...recentTapsRef.current, key].slice(-RECENT_TAP_LIMIT);
      }
      setPendingPushTarget(payload);
      tryConsumePendingTarget();
    },
    [tryConsumePendingTarget],
  );

  // Signed in: the bell's count; signed out: nobody's count and no leftover banners.
  useEffect(() => {
    if (isReady) {
      refreshUnreadCount(request).catch(() => undefined);
    } else {
      resetNotificationState();
      notificationBannerQueue.clear();
    }
    tryConsumePendingTarget();
  }, [isReady, request, tryConsumePendingTarget]);

  // The signed-in screens appear a moment after isReady (see RootStack) - retry then.
  useEffect(() => navigationRef.addListener('state', tryConsumePendingTarget), [tryConsumePendingTarget]);

  // Back in the foreground: only the cheap count, never the list.
  useEffect(() => {
    const subscription = AppState.addEventListener('change', state => {
      if (state === 'active' && isReadyRef.current) {
        refreshUnreadCount(request).catch(() => undefined);
      }
    });
    return () => subscription.remove();
  }, [request]);

  // The bell also catches up by itself while the app is open: a Push is the fast path, but one that never arrives (a device that gets no
  // APNs / FCM message, a lost message) must not leave the number stale until the person happens to open the notification list. One
  // cheap count read a minute, only in the foreground, only signed in, and never right after another read (refreshUnreadCountIfStale).
  useEffect(() => {
    if (!isReady) {
      return undefined;
    }
    const timer = setInterval(() => {
      if (AppState.currentState === 'active') {
        refreshUnreadCountIfStale(request).catch(() => undefined);
      }
    }, UNREAD_POLL_INTERVAL_MS);
    return () => clearInterval(timer);
  }, [isReady, request]);

  // A message while the app is in front - the same handling for Android (FCM) and iOS (APNs, which shows no system banner then).
  const handleForegroundMessage = useCallback(
    (remoteMessage: PushMessage | null | undefined) => {
      const event = parseSocialPushEvent(remoteMessage?.data);
      let countRefreshed = false;
      if (event) {
        emitSocialPushEvent(event);
        // Any notification-creating message changes the bell, with or without a banner (the count is re-read, never guessed).
        if (event.type === 'collectionContentChanged') {
          // A requester may have cancelled a proposal: an Owner's approval-request banner (visible or
          // queued) and the unread badge for it are re-checked against the server - the count after the banners, as before.
          countRefreshed = true;
          dropRetractedSubmissionBanners(notificationBannerQueue, request, event.collectionId, localeRef.current)
            .catch(() => undefined)
            .finally(() => refreshUnreadCount(request).catch(() => undefined));
        } else if (isReadyRef.current) {
          countRefreshed = true;
          refreshUnreadCount(request).catch(() => undefined);
        }
      }
      if (!isReadyRef.current) {
        return;
      }
      // Operator messages stay in the Inbox. Foreground delivery refreshes the Inbox/bell above,
      // without an automatic dialog or banner. A deliberate Inbox / background Push tap still opens the notice.
      if (event?.type === 'adminWarning' || event?.type === 'reportResult') return;
      const banner = bannerFromRemoteMessage(remoteMessage);
      if (banner) {
        notificationBannerQueue.enqueue(banner);
        if (!countRefreshed) {
          refreshUnreadCount(request).catch(() => undefined);
        }
      }
    },
    [request],
  );

  // FCM listeners: Android only (see fcmPlatform.ts).
  useEffect(() => {
    if (!isFcmPlatform()) {
      return;
    }
    return onMessage(getMessaging(), handleForegroundMessage);
  }, [handleForegroundMessage]);

  useEffect(() => {
    if (!isFcmPlatform()) {
      return;
    }
    return onNotificationOpenedApp(getMessaging(), handleTap);
  }, [handleTap]);

  // APNs listeners: iOS only (see apnsPush.ts) - the same handling as FCM's.
  useEffect(() => subscribeApnsForegroundMessages(handleForegroundMessage), [handleForegroundMessage]);
  useEffect(() => subscribeApnsOpenedMessages(handleTap), [handleTap]);

  // Cold start from a tap - one-shot by design.
  useEffect(() => {
    if (isFcmPlatform()) {
      getInitialNotification(getMessaging())
        .then(handleTap)
        .catch(() => undefined);
    } else if (isApnsPlatform()) {
      consumeInitialApnsMessage()
        .then(handleTap)
        .catch(() => undefined);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
}
