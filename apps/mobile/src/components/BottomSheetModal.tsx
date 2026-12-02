import { AppNativeModal as Modal } from './AppNativeModal';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Animated, StyleSheet, useWindowDimensions, View, type LayoutChangeEvent, type StyleProp, type ViewStyle } from 'react-native';
import { Pressable } from './Pressable';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { colors, radii, spacing, themedStyles } from '../theme/tokens';
import { centeredSurfaceSideInsets } from '../layout/safeAreaSides';
import { SheetHeader, useSheetDismissGesture } from './sheetDismissGesture';
import { KeyboardFieldScope } from './keyboardToolbar';

/** How long the backdrop fade / sheet slide takes - an animation duration, not a wait before showing anything. */
const ENTRANCE_MS = 200;

interface BottomSheetModalProps {
  readonly visible: boolean;
  readonly onClose: () => void;
  /**
   * The system back button / back gesture, when it should do something other than close the sheet (a sheet with inner pages steps back
   * first). The backdrop, the drag and the X always use onClose.
   */
  readonly onBack?: () => void;
  readonly onDismiss?: () => void;
  readonly children: ReactNode;
  /** Rendered inside the same native Modal after the sheet (e.g. a ConfirmDialog opened from it), so iOS never stacks two Modals. */
  readonly modalExtras?: ReactNode;
  readonly testID: string;
  /** False while the sheet's close is unavailable: a downward drag then does nothing (X / back follow onClose). */
  readonly dismissEnabled?: boolean;
  /** The sheet's title (its own Text) - in the shared SheetHeader, under the handle; the whole header drags the sheet. */
  readonly headerTitle?: ReactNode;
  /** Header buttons at the end of that row (X, List/Grid). */
  readonly headerActions?: ReactNode;
  /** The title row's own spacing. */
  readonly headerRowStyle?: StyleProp<ViewStyle>;
}

/**
 * Juple's bottom sheet (the participants popup, the 승인 대기 popups): content-driven height capped at
 * 75% of the screen, rounded top corners, dim backdrop, scrolling is the content's own job. ONE
 * controlled entrance driven by a single value (0 = not shown, 1 = shown): the dim backdrop fades in
 * and the sheet slides up from just below its own final position - and until the sheet has been laid
 * out once (its real height known) it is fully transparent, so no first frame ever shows an
 * unanimated white panel, a default-sized one, or one that is still resizing. The animation starts
 * from that first layout, not from a timer, and never again while the sheet stays open (the content
 * growing later changes nothing about it). The native Modal does not animate ("none") so the two
 * never stack; the whole window is translucent like every other modal here.
 *
 * The shared handle sits at its top, over the sheet's header: dragging anywhere in that header block downward closes the
 * sheet through onClose, like the backdrop and back. The content below scrolls as always.
 */
export function BottomSheetModal({ visible, onClose, onBack, onDismiss, children, modalExtras, testID, dismissEnabled = true, headerTitle, headerActions, headerRowStyle }: BottomSheetModalProps) {
  const insets = useSafeAreaInsets();
  const { height: windowHeight, width: windowWidth } = useWindowDimensions();
  const entrance = useRef(new Animated.Value(0)).current;
  const entranceStartedRef = useRef(false);
  const [sheetHeight, setSheetHeight] = useState<number | null>(null);
  const visibleRef = useRef(visible);
  visibleRef.current = visible;
  const gesture = useSheetDismissGesture({ dismissEnabled, isStillOpen: () => visibleRef.current, onDismiss: onClose, resetKey: visible });

  useEffect(() => {
    if (!visible) {
      entrance.setValue(0);
      entranceStartedRef.current = false;
      setSheetHeight(null);
    }
  }, [entrance, visible]);

  const handleSheetLayout = (event: LayoutChangeEvent) => {
    const height = event.nativeEvent.layout.height;
    if (height > 0 && !entranceStartedRef.current) {
      entranceStartedRef.current = true;
      setSheetHeight(height);
      Animated.timing(entrance, { duration: ENTRANCE_MS, toValue: 1, useNativeDriver: true }).start();
    }
  };

  return (
    <Modal animationType="none" navigationBarTranslucent onDismiss={onDismiss} onRequestClose={onBack ?? onClose} statusBarTranslucent transparent visible={visible}>
      <KeyboardFieldScope>
      <View style={styles.overlay}>
        <Animated.View pointerEvents="none" style={[StyleSheet.absoluteFill, styles.backdrop, { opacity: Animated.multiply(entrance, gesture.backdropOpacity) }]} testID={`${testID}-backdrop`} />
        <Pressable
          accessibilityElementsHidden
          importantForAccessibility="no-hide-descendants"
          onPress={onClose}
          style={StyleSheet.absoluteFill}
        />
        <Animated.View
          accessibilityViewIsModal
          onLayout={handleSheetLayout}
          style={[
            styles.sheet,
            { paddingBottom: spacing.lg + insets.bottom },
            // Clear of a band the system reserves along a side edge (iPhone Duo's status cluster) wherever the sheet reaches it.
            sideInsetPadding(centeredSurfaceSideInsets(windowWidth, BOTTOM_SHEET_MAX_WIDTH, insets)),
            {
              opacity: entrance,
              transform: [{ translateY: Animated.add(entrance.interpolate({ inputRange: [0, 1], outputRange: [sheetHeight ?? windowHeight, 0] }), gesture.dragY) }],
            },
          ]}
          testID={testID}
        >
          <SheetHeader
            actions={headerActions}
            gesture={gesture}
            rowStyle={headerRowStyle}
            style={styles.dragArea}
            testID={`${testID}-drag-area`}
            title={headerTitle}
          />
          <View style={styles.content}>{children}</View>
        </Animated.View>
      </View>
      {modalExtras}
      </KeyboardFieldScope>
    </Modal>
  );
}

/** The widest a bottom sheet gets (dp) - on a tablet the sheet stops here, so a grid inside it sizes its columns to this, not the window. */
export const BOTTOM_SHEET_MAX_WIDTH = 640;

function sideInsetPadding({ left, right }: { readonly left: number; readonly right: number }) {
  return { paddingLeft: spacing.lg + left, paddingRight: spacing.lg + right };
}

const styles = themedStyles(() => ({
  overlay: { flex: 1, justifyContent: 'flex-end' },
  backdrop: { backgroundColor: 'rgba(0,0,0,0.4)' },
  sheet: {
    alignSelf: 'center',
    backgroundColor: colors.surface,
    borderTopLeftRadius: radii.lg,
    borderTopRightRadius: radii.lg,
    maxHeight: '75%',
    maxWidth: BOTTOM_SHEET_MAX_WIDTH,
    padding: spacing.lg,
    // The shared handle takes the top edge (see SheetHeader).
    paddingTop: 0,
    width: '100%',
  },
  // Full width (over the sheet's side padding), so the whole header block - edge to edge - is the drag area.
  dragArea: { marginBottom: spacing.sm, marginHorizontal: -spacing.lg, paddingHorizontal: spacing.lg },
  content: { flexShrink: 1 },
}));
