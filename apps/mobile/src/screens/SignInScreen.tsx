import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ScrollView, Text, View } from 'react-native';
import { Pressable } from '../components/Pressable';
import { useAuth } from '../auth/AuthContext';
import type { SocialProvider } from '../auth/jupleAuthClient';
import { isJupleSignIn } from '../auth/signInMode';
import { SocialSignInButtons } from '../auth/SocialSignInButtons';
import { JupleBrandMark } from '../components/JupleBrandMark';
import { colors, themedStyles } from '../theme/tokens';

export function SignInScreen() {
  const { t } = useTranslation();
  const { signIn, isSigningIn, error } = useAuth();
  const [chosen, setChosen] = useState<SocialProvider | null>(null);

  return (
    // Scrolls only when a large system font or a short window needs it.
    <ScrollView contentContainerStyle={styles.container} testID="sign-in-screen">
      <JupleBrandMark size="large" style={styles.brand} />
      <Text style={styles.tagline}>
        {t('auth.taglineLine1')}
        {'\n'}
        {t('auth.taglineLine2')}
      </Text>
      {isJupleSignIn() ? (
        <View style={styles.social}>
          <SocialSignInButtons
            busy={isSigningIn ? chosen : null}
            disabled={isSigningIn}
            onSignIn={provider => {
              setChosen(provider);
              signIn(provider).catch(() => undefined);
            }}
          />
        </View>
      ) : (
        <Pressable
          accessibilityRole="button"
          disabled={isSigningIn}
          onPress={() => { signIn().catch(() => undefined); }}
          style={[styles.button, isSigningIn && styles.buttonDisabled]}
        >
          <Text style={styles.buttonLabel}>
            {isSigningIn ? t('auth.signingIn') : t('auth.signIn')}
          </Text>
        </Pressable>
      )}
      {error ? <Text accessibilityRole="alert" style={styles.error}>{error}</Text> : null}
    </ScrollView>
  );
}

const styles = themedStyles(() => ({
  container: {
    flexGrow: 1,
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 24,
    paddingVertical: 24,
  },
  social: {
    alignSelf: 'center',
    maxWidth: 360,
    width: '100%',
  },
  brand: {
    marginBottom: 16,
  },
  tagline: {
    fontSize: 15,
    textAlign: 'center',
    color: colors.textSecondary,
    marginBottom: 32,
  },
  button: {
    backgroundColor: colors.textPrimary,
    borderRadius: 8,
    paddingVertical: 14,
    paddingHorizontal: 32,
  },
  buttonDisabled: {
    opacity: 0.6,
  },
  buttonLabel: {
    color: colors.textInverse,
    fontSize: 16,
    fontWeight: '600',
  },
  error: {
    marginTop: 16,
    color: colors.dangerText,
    fontSize: 13,
    textAlign: 'center',
  },
}));
