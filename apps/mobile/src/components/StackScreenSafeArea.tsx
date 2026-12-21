import type { ReactNode } from 'react';
import { StyleSheet, type StyleProp, type ViewProps, type ViewStyle } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { SideInsetFrame } from './SideInsetFrame';
import { colors, themedStyles } from '../theme/tokens';

interface StackScreenSafeAreaProps extends Pick<ViewProps, 'testID'> {
  readonly children: ReactNode;
  readonly style?: StyleProp<ViewStyle>;
}

/**
 * Juple's screen layout invariant: no interactive content may render behind Android's system
 * navigation bar. The root container every stack screen with a native header (back button + title
 * - i.e. one with no Juple tab bar below it to already reserve that inset, unlike MainTabs' own tab
 * screens - see those screens' own `edges={['top']}` SafeAreaView) should render as its outermost
 * element.
 *
 * `edges={['bottom']}` only (never 'top', which the native header already handles) makes
 * react-native-safe-area-context apply the real bottom inset as actual View padding on this
 * container - not just scrollable content padding. Folding insets.bottom into only a
 * FlatList/ScrollView's `contentContainerStyle` (or even the list's own `style`) is not enough on a
 * real device: it only reserves *scroll* space, which a short screen or a scroll position short of
 * the very end never actually pushes past the real bottom edge - it does not shrink the rendered
 * viewport itself, so content can still be laid out behind the translucent system nav bar. Giving
 * THIS container real padding instead physically shrinks every child's available height, so a
 * flex:1 FlatList/ScrollView inside it can never render a pixel under the system nav bar, regardless
 * of scroll position or content length. The padding band itself is filled by this same container's
 * own opaque background, so it reads as a solid,
 * fully separate area rather than translucent app content showing through the system bar.
 *
 * The left and right edges too: iPhone Duo (iOS 27.1 SDK) reports the band along its right edge that holds the status cluster and
 * camera as the right inset, and content laid out to the full width sat under the clock and Wi-Fi there. Elsewhere they are 0 in
 * portrait, so nothing moves. They come from the SideInsetFrame around the SafeAreaView (start / end for the current direction), not
 * from SafeAreaView's left / right edges: React Native swaps a physical left / right padding when the app was launched in a
 * right-to-left language, which put the Duo's right band on the left in Arabic. The frame takes the screen's background, so the band
 * it reserves reads as part of the screen.
 */
export function StackScreenSafeArea({ children, style, testID }: StackScreenSafeAreaProps) {
  const background = StyleSheet.flatten(style)?.backgroundColor;
  return (
    <SideInsetFrame style={[styles.screen, background !== undefined ? { backgroundColor: background } : null]}>
      <SafeAreaView edges={['bottom']} style={[styles.screen, style]} testID={testID}>
        {children}
      </SafeAreaView>
    </SideInsetFrame>
  );
}

const styles = themedStyles(() => ({
  screen: { backgroundColor: colors.background, flex: 1 },
}));
