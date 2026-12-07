import { useFocusEffect } from '@react-navigation/native';
import { useCallback } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, AppState, ScrollView, Text, View } from 'react-native';
import { useAuth } from '../auth/AuthContext';
import { ComplimentaryAccessCard, MembershipHeader, TrialPeriodCard } from '../billing/MembershipHeader';
import { describeComplimentaryAccess, describeTrialProgress, membershipBadge } from '../billing/membershipModel';
import { describeSubscription, isSubscribedView } from '../billing/subscriptionStatus';
import { useSubscriptionEntryState } from '../billing/useSubscriptionEntry';
import { StackScreenSafeArea } from '../components/StackScreenSafeArea';
import { colors, radii, spacing, themedStyles } from '../theme/tokens';
import { SubscriptionScreen } from './SubscriptionScreen';

/**
 * 멤버십: the one place a person sees their membership. Where a subscription can really be started or managed (the store catalog -
 * Google Play on Android, the App Store on iOS - says billing is on, while the paid program is live) it IS the subscription screen - price
 * from the store, 구독하기 / 구독 관리 / 구매 복원. Everywhere else (a store that is not configured) it is a read-only status page: the one status the Backend
 * reported, that the status follows the Juple account across Android, iOS and the web, and that saved data is not deleted. It states no price,
 * no term and no end date that the Backend did not send, and it never offers a purchase the app cannot complete. The route itself exists only
 * while the Backend says the program is live (navigation/RootStack), so before activation nobody reaches it.
 */
export function MembershipScreen() {
  const entry = useSubscriptionEntryState();
  // Opening the screen re-reads the account's status from the server, so the days left and the status are the server's current ones -
  // and so does coming back to the app while it is open (an operator grant or a store change made meanwhile). Events only, no polling.
  const { refreshEntitlement } = useAuth();
  useFocusEffect(
    useCallback(() => {
      refreshEntitlement().catch(() => undefined);
      const subscription = AppState.addEventListener('change', next => {
        if (next === 'active') {
          refreshEntitlement().catch(() => undefined);
        }
      });
      return () => subscription.remove();
    }, [refreshEntitlement]),
  );
  if (entry === 'available') {
    return <SubscriptionScreen />;
  }
  if (entry === 'loading') {
    return (
      <StackScreenSafeArea style={styles.safeArea}>
        <View style={styles.center}><ActivityIndicator testID="membership-loading" /></View>
      </StackScreenSafeArea>
    );
  }
  return <MembershipStatus />;
}

function MembershipStatus() {
  const { t, i18n } = useTranslation();
  const { entitlement, storeSubscription } = useAuth();
  const view = describeSubscription(storeSubscription, entitlement);
  const trial = view.kind === 'trial' ? describeTrialProgress(entitlement) : null;
  // A live free membership from Juple (Admin) is access in its own right: an older, refunded or expired store purchase is not "ended" for
  // this person, and there is nothing to buy. A store subscription that is live at the same time is still shown as it is.
  const complimentary = describeComplimentaryAccess(entitlement);
  const subscribed = isSubscribedView(view);
  const formatDate = (iso: string) => new Intl.DateTimeFormat(i18n.language, { year: 'numeric', month: 'long', day: 'numeric' }).format(new Date(iso));

  let status: string | null = null;
  switch (view.kind) {
    case 'trial':
      status = view.endsAtUtc ? t('membership.statusTrial', { date: formatDate(view.endsAtUtc) }) : null;
      break;
    case 'active':
    case 'gracePeriod':
    case 'canceled':
      status = t('membership.statusActive');
      break;
    case 'expired':
    case 'revoked':
      status = t('membership.statusEnded');
      break;
    case 'none':
      status = entitlement?.status === 'expired' ? t('membership.statusEnded') : t('membership.statusNone');
      break;
    default:
      status = null;
  }

  if (complimentary && !subscribed) {
    status = null;
  }

  return (
    <StackScreenSafeArea style={styles.safeArea}>
      <ScrollView contentContainerStyle={styles.content}>
        <MembershipHeader badge={complimentary && !subscribed ? 'complimentary' : membershipBadge(view, entitlement, false)} />
        {trial ? <TrialPeriodCard trial={trial} /> : null}
        {complimentary ? <ComplimentaryAccessCard access={complimentary} /> : null}
        {status && !trial ? (
          <View style={styles.card} testID="membership-status">
            <Text lineBreakStrategyIOS="hangul-word" style={styles.status}>{status}</Text>
          </View>
        ) : null}
        {complimentary ? null : <Text lineBreakStrategyIOS="hangul-word" style={styles.paragraph} testID="membership-cannot-subscribe">{t('membership.cannotSubscribeHere')}</Text>}
        <Text lineBreakStrategyIOS="hangul-word" style={styles.paragraph}>{t('membership.sharedAccount')}</Text>
        <Text lineBreakStrategyIOS="hangul-word" style={styles.paragraph}>{t('membership.dataKept')}</Text>
      </ScrollView>
    </StackScreenSafeArea>
  );
}

const styles = themedStyles(() => ({
  safeArea: { backgroundColor: colors.background, flex: 1 },
  center: { alignItems: 'center', flex: 1, justifyContent: 'center' },
  content: { padding: spacing.xl, rowGap: spacing.md },
  card: { backgroundColor: colors.brandSoft, borderRadius: radii.lg, padding: spacing.lg },
  status: { color: colors.textPrimary, fontSize: 16, fontWeight: '700', lineHeight: 23 },
  paragraph: { color: colors.textSecondary, fontSize: 14, lineHeight: 21 },
}));
