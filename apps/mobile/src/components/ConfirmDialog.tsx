import { AppNativeModal as Modal } from './AppNativeModal';
import { createContext, useContext, useEffect, useRef, type ReactNode } from 'react';
import { Platform, ScrollView, StyleSheet, Text, View } from 'react-native';
import { SafeAreaInsetsContext, type EdgeInsets } from 'react-native-safe-area-context';
import { Pressable } from './Pressable';
import { colors, radii, spacing, themedStyles } from '../theme/tokens';
import { DialogActions } from './DialogActions';
import { KeyboardFieldScope } from './keyboardToolbar';
import { usePhysicalSidePadding } from '../layout/safeAreaSides';

interface ConfirmDialogProps {
  readonly visible: boolean;
  readonly busy?: boolean;
  readonly title: string;
  readonly message: string;
  /** Omit together with onCancel to render a single-button, alert-only variant (no cancel action). */
  readonly cancelLabel?: string;
  readonly confirmLabel: string;
  readonly onCancel?: () => void;
  readonly onConfirm: () => void;
  /** Back and backdrop handling when dismissing differs from either button. */
  readonly onRequestClose?: () => void;
  /** Styles the confirm button as the destructive action (default). Set false for a neutral confirm. */
  readonly destructive?: boolean;
  /** Optional content between the message and the buttons (e.g. a Collection's profile) - the dialog stays the one shared shape. */
  readonly children?: ReactNode;
  /**
   * Default true: Android Back and a tap outside the card use onRequestClose, or the cancel button (confirm for single-button notices).
   * Set false for a dialog that must be answered with its button and nothing else (the required app update): Back and an
   * outside tap then do NOTHING - the dialog stays, and no action (such as opening a store) is started by a stray gesture.
   */
  readonly dismissable?: boolean;
  /**
   * iOS: the dialog has finished going away (React Native's Modal onDismiss). For an action that presents system UI of its own (the
   * sign-in sheet), which iOS cannot present while this dialog's own view controller is still being dismissed.
   */
  readonly onDismiss?: () => void;
}

/**
 * Juple's one shared dialog for every app-owned confirmation/alert (item delete, account delete,
 * unsaved changes, sign-out, ...) - replaces per-screen native Alert.alert calls so wording/styling
 * stays identical everywhere. New app-owned confirmations/alerts should use this component rather
 * than Alert.alert or a bespoke Modal. OS-owned UI (permission dialogs, share sheet, image picker,
 * browser, auth system UI) is out of scope and must stay native.
 *
 * Two shapes: a two-button confirm (cancelLabel + onCancel both provided) or a single-button,
 * alert-only variant (both omitted) for a notice with no cancel action. The buttons are the shared
 * DialogActions - centered labels that wrap, stacking only when a long translation needs it.
 */
export function ConfirmDialog({
  visible,
  busy = false,
  title,
  message,
  cancelLabel,
  confirmLabel,
  onCancel,
  onConfirm,
  onRequestClose,
  destructive = true,
  children,
  dismissable = true,
  onDismiss,
}: ConfirmDialogProps) {
  const dismiss = dismissable && !busy ? (onRequestClose ?? onCancel ?? onConfirm) : ignoreDismissRequest;

  // A single-button NOTICE with nothing to say (an empty message) is nothing to show. A caller whose failure was already explained
  // elsewhere - the subscription prompt - passes '' as its message (see isHandledSubscriptionRefusal); the dialog is answered as
  // dismissed at once, so the caller's own state closes and its next message opens normally. Not time based: it is the message.
  const isEmptyNotice = visible && !onCancel && !message;
  // iOS draws the modal over the whole screen (status bar, notch, home indicator): the card stays inside the real insets. A long text or
  // a large accessibility font scrolls INSIDE the card, so the buttons always stay on screen.
  const insets = useContext(InsetsContext);
  const sidePadding = usePhysicalSidePadding(Math.max(spacing.xl, (insets?.left ?? 0) + spacing.md), Math.max(spacing.xl, (insets?.right ?? 0) + spacing.md));
  const frame = Platform.OS === 'ios' && insets
    ? {
        paddingTop: Math.max(spacing.xl, insets.top + spacing.md),
        paddingBottom: Math.max(spacing.xl, insets.bottom + spacing.md),
        // A side edge too: iPhone Duo reserves a band on the right for its status cluster (0 elsewhere in portrait).
        ...sidePadding,
      }
    : null;
  const isShown = visible && !isEmptyNotice;
  const onConfirmRef = useRef(onConfirm);
  onConfirmRef.current = onConfirm;
  useEffect(() => {
    if (isEmptyNotice) {
      onConfirmRef.current();
    }
  }, [isEmptyNotice]);

  return (
    <Modal animationType="fade" onDismiss={onDismiss} onRequestClose={dismiss} transparent visible={isShown}>
      <KeyboardFieldScope>
      <View style={[styles.overlay, frame]}>
        <Pressable
          accessibilityElementsHidden
          importantForAccessibility="no-hide-descendants"
          onPress={dismiss}
          style={StyleSheet.absoluteFill}
        />
        <View accessibilityViewIsModal style={styles.card}>
          <ScrollView bounces={false} style={styles.scroll}>
            <Text lineBreakStrategyIOS="hangul-word" style={styles.title}>{title}</Text>
            {/* An empty message means a title-only confirmation. */}
            {message ? <Text lineBreakStrategyIOS="hangul-word" style={styles.message}>{message}</Text> : null}
            {children}
          </ScrollView>
          <View style={styles.actions}>
            <DialogActions
              actions={[
                ...(onCancel && cancelLabel ? [{ label: cancelLabel, onPress: onCancel, disabled: busy, tone: 'secondary' as const }] : []),
                { label: confirmLabel, onPress: onConfirm, disabled: busy, busy, tone: destructive ? ('destructive' as const) : ('neutral' as const) },
              ]}
            />
          </View>
        </View>
      </View>
      </KeyboardFieldScope>
    </Modal>
  );
}

/** The app's safe-area insets when a provider is above; none otherwise (a dialog rendered on its own, a test) - never a crash. */
const InsetsContext = SafeAreaInsetsContext ?? createContext<EdgeInsets | null>(null);

/** Back / outside tap on a dialog that can only be answered with its button: consumed, nothing happens. */
function ignoreDismissRequest(): void {}

const styles = themedStyles(() => ({
  overlay: {
    alignItems: 'center',
    backgroundColor: 'rgba(0, 0, 0, 0.4)',
    flex: 1,
    justifyContent: 'center',
    padding: spacing.xl,
  },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radii.lg,
    // Full width on phones (inside the overlay's padding), but capped on large/unfolded screens -
    // without the cap the card stretches to nearly the whole ~840dp width of an unfolded foldable
    // and stops reading as a dialog.
    maxWidth: 400,
    // Never taller than the space inside the insets: the text scrolls, the buttons stay.
    maxHeight: '100%',
    padding: spacing.xl,
    width: '100%',
  },
  scroll: {
    flexGrow: 0,
    flexShrink: 1,
  },
  title: {
    color: colors.textPrimary,
    fontSize: 17,
    fontWeight: '700',
  },
  message: {
    color: colors.textSecondary,
    fontSize: 14,
    marginTop: spacing.sm,
  },
  actions: {
    marginTop: spacing.xl,
  },
}));
