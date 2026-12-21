import { AppNativeModal as Modal } from './AppNativeModal';
import type { ComponentType, ReactNode } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { Pressable } from './Pressable';
import { colors, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import { useSideInsets, usePhysicalSidePadding } from '../layout/safeAreaSides';
import { KeyboardFieldScope } from './keyboardToolbar';

const ICON_SIZE = 20;
/** 취소's height: 48 on both platforms (never under the touch target - iOS 44pt, Android 48dp). */
const CANCEL_MIN_HEIGHT = Math.max(48, minTouchTarget);

export interface ActionMenuDialogAction {
  readonly label: string;
  readonly destructive?: boolean;
  /**
   * An optional leading icon (one of src/icons), drawn in the row's own color - danger for a
   * destructive row. Decoration only: the whole row is the button and its label is what is announced.
   */
  readonly icon?: ComponentType<{ readonly color?: string; readonly size?: number }>;
  readonly onPress: () => void;
  /** Shown but not pressable (for example while the state the action depends on is still unknown). */
  readonly disabled?: boolean;
}

/**
 * A small centered menu of actions with 취소 at the bottom. A menu whose rows have icons lists them
 * start-aligned behind one icon column; a menu without icons keeps its centered labels.
 */
export function ActionMenuDialog({ visible, title, header, actions, cancelLabel, onCancel, onDismiss }: {
  readonly visible: boolean;
  readonly title?: string;
  /** Optional content above the actions, set off from them by a divider (e.g. a link's quick reactions). */
  readonly header?: ReactNode;
  readonly actions: readonly ActionMenuDialogAction[];
  readonly cancelLabel: string;
  readonly onCancel: () => void;
  /** iOS only (React Native's Modal): the menu has finished closing - see ProfileEditScreen for why that matters. */
  readonly onDismiss?: () => void;
}) {
  const hasIcons = actions.some(action => action.icon !== undefined);
  // Clear of a band the system reserves along a side edge (iPhone Duo's status cluster); 0 elsewhere in portrait.
  const sides = useSideInsets();
  const sidePadding = usePhysicalSidePadding(spacing.xl + sides.left, spacing.xl + sides.right);
  return <Modal animationType="fade" onDismiss={onDismiss} onRequestClose={onCancel} transparent visible={visible}>
    <KeyboardFieldScope>
    <View style={[styles.overlay, { ...sidePadding }]}><Pressable accessibilityElementsHidden importantForAccessibility="no-hide-descendants" onPress={onCancel} style={StyleSheet.absoluteFill} /><View accessibilityViewIsModal style={styles.card}>
      {title ? <Text style={styles.title}>{title}</Text> : null}
      {header ? <View style={actions.length > 0 ? styles.header : undefined}>{header}</View> : null}
      {actions.map(action => {
        const color = action.destructive ? colors.destructiveText : colors.textPrimary;
        const Icon = action.icon;
        return <Pressable
          accessibilityLabel={action.label}
          accessibilityRole="button"
          disabled={action.disabled}
          accessibilityState={{ disabled: action.disabled === true }}
          key={action.label}
          onPress={action.onPress}
          style={({ pressed }) => [styles.action, hasIcons && styles.actionWithIcon, pressed && styles.pressed]}
        >
          {hasIcons ? (
            <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.icon}>
              {Icon ? <Icon color={color} size={ICON_SIZE} /> : null}
            </View>
          ) : null}
          <Text style={[styles.label, hasIcons && styles.labelWithIcon, { color }, action.disabled && styles.disabled]}>{action.label}</Text>
        </Pressable>;
      })}
      {/* 취소: its own row under a divider; the area is exactly the 48dp pressed rectangle, with nothing above or below it. */}
      <View style={styles.cancelArea}>
        <Pressable accessibilityRole="button" onPress={onCancel} style={({ pressed }) => [styles.cancel, pressed && styles.pressed]} testID="action-menu-cancel">
          <Text style={styles.label}>{cancelLabel}</Text>
        </Pressable>
      </View>
    </View></View>
    </KeyboardFieldScope>
  </Modal>;
}

const styles = themedStyles(() => ({
  overlay: { alignItems: 'center', backgroundColor: 'rgba(0,0,0,0.4)', flex: 1, justifyContent: 'center', padding: spacing.xl },
  // The bottom padding is small on purpose: 취소 is the last row, so its pressed background (48dp) is the only space under the divider.
  card: { backgroundColor: colors.surface, borderRadius: radii.lg, minWidth: 260, paddingBottom: spacing.xs, paddingHorizontal: spacing.md, paddingTop: spacing.md, width: '100%' },
  title: { color: colors.textPrimary, fontSize: 17, fontWeight: '700', marginBottom: spacing.sm },
  action: { borderRadius: radii.md, paddingHorizontal: spacing.md, paddingVertical: spacing.md },
  actionWithIcon: { alignItems: 'center', flexDirection: 'row', gap: spacing.md, minHeight: minTouchTarget },
  header: { borderBottomColor: colors.divider, borderBottomWidth: 1, marginBottom: spacing.xs, paddingBottom: spacing.xs },
  disabled: { opacity: 0.4 },
  pressed: { backgroundColor: colors.surfaceMuted },
  icon: { alignItems: 'center', flexShrink: 0, height: ICON_SIZE + 2, justifyContent: 'center', width: ICON_SIZE + 2 },
  // The divider, then the button itself: no margin or padding between them, so the area is exactly the button's height.
  cancelArea: { borderTopColor: colors.divider, borderTopWidth: 1 },
  // Exactly the touch-target height, no extra vertical padding: the pressed background is the button, not the button plus padding.
  cancel: { borderRadius: radii.md, justifyContent: 'center', minHeight: CANCEL_MIN_HEIGHT, paddingHorizontal: spacing.md, paddingVertical: 0 },
  label: { color: colors.textPrimary, fontSize: 16, fontWeight: '600', textAlign: 'center' },
  labelWithIcon: { flex: 1, flexShrink: 1, textAlign: 'auto' },
}));
