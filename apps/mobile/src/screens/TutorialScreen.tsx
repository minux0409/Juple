import { useNavigation } from '@react-navigation/native';
import type { NativeStackNavigationProp } from '@react-navigation/native-stack';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { BackHandler, PanResponder, ScrollView, Text, View } from 'react-native';
import { Pressable } from '../components/Pressable';
import { SafeAreaView } from 'react-native-safe-area-context';
import { SideInsetFrame } from '../components/SideInsetFrame';
import { CloseIcon } from '../icons/CloseIcon';
import { useLayoutDirection } from '../i18n/layoutDirection';
import type { RootStackParamList } from '../navigation/RootStack';
import { TutorialPage } from '../support/TutorialPage';
import { TUTORIAL_PAGES } from '../support/tutorialPages';
import { colors, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';

const SWIPE_DISTANCE = 50;

/**
 * Juple 소개: the six-page introduction, opened only from 도움말 (it is no longer part of signing up - the on-screen tour is the
 * automatic first run). Closing it - the close button or Android back - returns to where it was opened and records nothing. Pages are
 * bundled static content. Next / swipe move between pages; a page that is too tall for a small screen or a long translation
 * scrolls, with the buttons always in reach.
 */
export function TutorialScreen() {
  const { t } = useTranslation();
  const navigation = useNavigation<NativeStackNavigationProp<RootStackParamList>>();
  const direction = useLayoutDirection();
  const [pageIndex, setPageIndex] = useState(0);
  const isLastPage = pageIndex === TUTORIAL_PAGES.length - 1;
  const isFinishing = useRef(false);

  const finish = useCallback(() => {
    if (isFinishing.current) {
      return;
    }
    isFinishing.current = true;
    navigation.goBack();
  }, [navigation]);

  // Android back closes it.
  useEffect(() => {
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      finish();
      return true;
    });
    return () => subscription.remove();
  }, [finish]);

  const goTo = useCallback((next: number) => setPageIndex(Math.max(0, Math.min(TUTORIAL_PAGES.length - 1, next))), []);

  // Horizontal swipe between pages, only when the gesture is clearly horizontal (a page's own vertical scroll is untouched).
  const pageIndexRef = useRef(pageIndex);
  pageIndexRef.current = pageIndex;
  const swipe = useMemo(
    () => PanResponder.create({
      onMoveShouldSetPanResponder: (_event, gesture) => Math.abs(gesture.dx) > 20 && Math.abs(gesture.dx) > Math.abs(gesture.dy) * 1.5,
      onPanResponderRelease: (_event, gesture) => {
        if (Math.abs(gesture.dx) < SWIPE_DISTANCE) {
          return;
        }
        // Content moves the way the finger does: left reveals the next page in LTR, the previous one in RTL.
        const towardsNext = direction === 'rtl' ? gesture.dx > 0 : gesture.dx < 0;
        goTo(pageIndexRef.current + (towardsNext ? 1 : -1));
      },
    }),
    [direction, goTo],
  );

  return (
    // The side insets come from the frame (start / end): a SafeAreaView left / right edge is swapped in an RTL launch.
    <SideInsetFrame style={styles.safeArea}>
      <SafeAreaView edges={['top', 'bottom']} style={styles.safeArea} testID="tutorial-screen">
        <View style={styles.topBar}>
          <Pressable accessibilityLabel={t('tutorial.close')} accessibilityRole="button" onPress={finish} style={styles.skipButton} testID="tutorial-close">
            <CloseIcon color={colors.textSecondary} size={22} />
          </Pressable>
        </View>
        <View style={styles.body} {...swipe.panHandlers}>
          <ScrollView contentContainerStyle={styles.pageContent} key={pageIndex} testID="tutorial-scroll">
            <TutorialPage page={TUTORIAL_PAGES[pageIndex]} />
          </ScrollView>
        </View>
        <View style={styles.footer}>
          {/* One announcement for the whole indicator ("2 / 5"), not one per dot. */}
          <View accessibilityLabel={t('tutorial.progress', { current: pageIndex + 1, total: TUTORIAL_PAGES.length })} accessible style={styles.dots} testID="tutorial-progress">
            <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.dotsRow}>
              {TUTORIAL_PAGES.map((page, index) => (
                <View key={page.id} style={[styles.dot, index === pageIndex && styles.dotActive]} />
              ))}
            </View>
          </View>
          <Pressable
            accessibilityRole="button"
            onPress={() => (isLastPage ? finish() : goTo(pageIndex + 1))}
            style={styles.primaryButton}
            testID="tutorial-next"
          >
            <Text numberOfLines={2} style={styles.primaryLabel}>{isLastPage ? t('tutorial.start') : t('tutorial.next')}</Text>
          </Pressable>
        </View>
      </SafeAreaView>
    </SideInsetFrame>
  );
}

const styles = themedStyles(() => ({
  safeArea: { backgroundColor: colors.background, flex: 1 },
  topBar: { alignItems: 'flex-end', paddingHorizontal: spacing.lg, paddingTop: spacing.sm },
  skipButton: { alignItems: 'center', justifyContent: 'center', minHeight: minTouchTarget, minWidth: minTouchTarget, paddingHorizontal: spacing.sm },
  skipLabel: { color: colors.textSecondary, fontSize: 15, fontWeight: '600' },
  body: { flex: 1 },
  pageContent: { alignItems: 'center', flexGrow: 1, justifyContent: 'center' },
  footer: { alignItems: 'center', alignSelf: 'center', maxWidth: 480, padding: spacing.xl, paddingTop: spacing.md, rowGap: spacing.lg, width: '100%' },
  dots: { alignItems: 'center', minHeight: 20, justifyContent: 'center' },
  dotsRow: { columnGap: spacing.sm, flexDirection: 'row' },
  dot: { backgroundColor: colors.inputBorder, borderRadius: 4, height: 8, width: 8 },
  dotActive: { backgroundColor: colors.brand, width: 22 },
  primaryButton: { alignItems: 'center', alignSelf: 'stretch', backgroundColor: colors.brand, borderRadius: radii.md, justifyContent: 'center', minHeight: minTouchTarget + 4, paddingHorizontal: spacing.lg },
  primaryLabel: { color: colors.onBrand, fontSize: 16, fontWeight: '700', textAlign: 'center' },
}));
