import type { ReactNode } from 'react';
import { StyleSheet, View, type StyleProp, type ViewProps, type ViewStyle } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { usePhysicalSidePadding } from '../layout/safeAreaSides';

interface TabScreenSafeAreaProps extends Pick<ViewProps, 'onTouchStart' | 'testID'> {
  readonly children: ReactNode;
  readonly style?: StyleProp<ViewStyle>;
}

/**
 * The root container of a bottom-tab screen (Home, 보관함, 컬렉션, 내 페이지): keeps the content below the status bar / notch.
 *
 * The top inset comes from the SafeAreaProvider's context (`useSafeAreaInsets`), which already holds the measured window insets
 * when the screen first renders - so the very first frame is laid out at the final position. The native `SafeAreaView` used before
 * measured its own inset only once its view was attached to the window and then applied it a frame later: every tab mounts lazily
 * on its first visit, so after each cold start every tab's header first appeared one status-bar height too high and then dropped
 * into place (once per tab). The top, left and right edges: the tab bar below already reserves the bottom inset, and the stack
 * screens use StackScreenSafeArea. The side insets are the system's own: on iPhone Duo (iOS 27.1 SDK) the status cluster and
 * camera sit in a band along the right edge that the system reports as the right safe-area inset with a top inset of 0, so a
 * header laid out by the top inset alone put its trailing buttons under the clock and Wi-Fi. Elsewhere they are 0 in portrait.
 *
 * A padding in `style` on any of those edges is kept and the inset added to it (the same as SafeAreaView's padding mode). The side
 * insets are physical, so they go out as start / end for the current direction (usePhysicalSidePadding): as paddingLeft / Right an
 * Arabic launch swapped them and the screen moved under the Duo's status band.
 */
export function TabScreenSafeArea({ children, style, onTouchStart, testID }: TabScreenSafeAreaProps) {
  const { top, left, right } = useSafeAreaInsets();
  const own = StyleSheet.flatten(style);
  const ownPadding = (edge: unknown) => (typeof edge === 'number' ? edge : 0);
  const paddingTop = top + ownPadding(own?.paddingTop);
  const sidePadding = usePhysicalSidePadding(left + ownPadding(own?.paddingLeft), right + ownPadding(own?.paddingRight));
  return (
    <View onTouchStart={onTouchStart} style={[style, { paddingTop, ...sidePadding }]} testID={testID}>
      {children}
    </View>
  );
}
