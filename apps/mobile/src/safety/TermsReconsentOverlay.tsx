import { useEffect } from 'react';
import { Keyboard, Modal, Platform, StyleSheet, View } from 'react-native';
import { FullWindowOverlay } from 'react-native-screens';
import { TermsAgreement } from './TermsAgreement';
import type { TermsOnboarding } from './useTermsOnboarding';

/**
 * The Agreement asked again while the app is open: drawn OVER the current screens, which stay mounted, so a half-written memo or a
 * link under review is still there afterwards. There is no way to dismiss it without agreeing (same as after sign-in).
 * iOS needs a full-window overlay: a modal cannot be presented while another modal screen is already up.
 */
export function TermsReconsentOverlay({ terms }: { readonly terms: TermsOnboarding }) {
  useEffect(() => Keyboard.dismiss(), []);

  if (Platform.OS === 'ios') {
    return (
      <FullWindowOverlay>
        <View accessibilityViewIsModal style={StyleSheet.absoluteFill}>
          <TermsAgreement inlineDetail terms={terms} />
        </View>
      </FullWindowOverlay>
    );
  }
  return (
    <Modal animationType="fade" onRequestClose={() => undefined} visible>
      <TermsAgreement terms={terms} />
    </Modal>
  );
}
