import type { ReactNode } from 'react';
import { View, type StyleProp, type ViewStyle } from 'react-native';
import { usePhysicalSidePadding, useSideInsets } from '../layout/safeAreaSides';

interface SideInsetFrameProps {
  readonly children: ReactNode;
  readonly style?: StyleProp<ViewStyle>;
}

/**
 * A plain View that keeps its content clear of the system's side insets (iPhone Duo's status / camera band on the right edge; 0 on
 * other phones in portrait), as start / end padding for the current direction (usePhysicalSidePadding).
 *
 * Wrap a native SafeAreaView in it rather than giving that view the side padding: the native view always writes its own left / right
 * padding (0 for an edge it does not handle), and an RTL launch turns those into start / end - over any start / end it was given.
 */
export function SideInsetFrame({ children, style }: SideInsetFrameProps) {
  const { left, right } = useSideInsets();
  const sidePadding = usePhysicalSidePadding(left, right);
  return <View style={[style, sidePadding]}>{children}</View>;
}
