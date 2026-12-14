import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Image, Text, View } from 'react-native';
import Svg, { Path } from 'react-native-svg';
import { Pressable } from '../components/Pressable';
import { useTheme } from '../theme/ThemeContext';
import { minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import type { SocialProvider } from './jupleAuthClient';

/**
 * The only two ways to sign in - and to sign up: a first sign-in creates the account. Both follow the providers' own brand rules;
 * nothing here is redrawn or recoloured:
 *  - Google (developers.google.com/identity/branding-guidelines): the "G" is cropped from Google's published sign-in assets; the
 *    button colours are Google's light / dark theme values.
 *  - Apple (Human Interface Guidelines, Sign in with Apple): the logo is the vector Apple's own Sign in with Apple JS draws (its
 *    built-in padding included, at the button's height); black on light screens, white on dark ones; Apple's approved titles.
 */

const GOOGLE_G_LIGHT = require('./brand/google-g-light.png');
const GOOGLE_G_DARK = require('./brand/google-g-dark.png');

const APPLE_LOGO_PATH =
  'M28.2226562,20.3846154 C29.0546875,20.3846154 30.0976562,19.8048315 30.71875,19.0317864 C31.28125,18.3312142 31.6914062,17.352829 31.6914062,16.3744437 C31.6914062,16.2415766 31.6796875,16.1087095 31.65625,16 C30.7304687,16.0362365 29.6171875,16.640178 28.9492187,17.4494596 C28.421875,18.06548 27.9414062,19.0317864 27.9414062,20.0222505 C27.9414062,20.1671964 27.9648438,20.3121424 27.9765625,20.3604577 C28.0351562,20.3725366 28.1289062,20.3846154 28.2226562,20.3846154 Z M25.2929688,35 C26.4296875,35 26.9335938,34.214876 28.3515625,34.214876 C29.7929688,34.214876 30.109375,34.9758423 31.375,34.9758423 C32.6171875,34.9758423 33.4492188,33.792117 34.234375,32.6325493 C35.1132812,31.3038779 35.4765625,29.9993643 35.5,29.9389701 C35.4179688,29.9148125 33.0390625,28.9122695 33.0390625,26.0979021 C33.0390625,23.6579784 34.9140625,22.5588048 35.0195312,22.474253 C33.7773438,20.6382708 31.890625,20.5899555 31.375,20.5899555 C29.9804688,20.5899555 28.84375,21.4596313 28.1289062,21.4596313 C27.3554688,21.4596313 26.3359375,20.6382708 25.1289062,20.6382708 C22.8320312,20.6382708 20.5,22.5950413 20.5,26.2911634 C20.5,28.5861411 21.3671875,31.013986 22.4335938,32.5842339 C23.3476562,33.9129053 24.1445312,35 25.2929688,35 Z';

const BUTTON_HEIGHT = 48;

interface SocialSignInButtonsProps {
  readonly onSignIn: (provider: SocialProvider) => void;
  /** A sign-in is running: both are disabled and the chosen one shows progress. */
  readonly busy?: SocialProvider | null;
  readonly disabled?: boolean;
}

export function SocialSignInButtons({ onSignIn, busy = null, disabled = false }: SocialSignInButtonsProps) {
  const { t } = useTranslation();
  const { isDark } = useTheme();
  const isDisabled = disabled || busy !== null;
  const googleColors = isDark
    ? { backgroundColor: '#131314', borderColor: '#8E918F', color: '#E3E3E3' }
    : { backgroundColor: '#FFFFFF', borderColor: '#747775', color: '#1F1F1F' };
  const appleColors = isDark
    ? { backgroundColor: '#FFFFFF', borderColor: '#FFFFFF', color: '#000000' }
    : { backgroundColor: '#000000', borderColor: '#000000', color: '#FFFFFF' };

  const button = (provider: SocialProvider) => {
    const { color, ...surface } = provider === 'google' ? googleColors : appleColors;
    const label = t(provider === 'google' ? 'auth.continueWithGoogle' : 'auth.continueWithApple');
    return (
      <Pressable
        accessibilityLabel={label}
        accessibilityRole="button"
        accessibilityState={{ busy: busy === provider, disabled: isDisabled }}
        disabled={isDisabled}
        onPress={() => onSignIn(provider)}
        style={[styles.button, surface, isDisabled && busy !== provider && styles.disabled]}
        testID={`sign-in-${provider}`}
      >
        {busy === provider ? (
          <ActivityIndicator color={color} />
        ) : (
          <>
            {provider === 'google' ? (
              <Image accessibilityElementsHidden importantForAccessibility="no" source={isDark ? GOOGLE_G_DARK : GOOGLE_G_LIGHT} style={styles.googleLogo} />
            ) : (
              <Svg height={BUTTON_HEIGHT - 2} viewBox="6 6 44 44" width={BUTTON_HEIGHT - 2}>
                <Path d={APPLE_LOGO_PATH} fill={color} />
              </Svg>
            )}
            <Text numberOfLines={2} style={[styles.label, { color }]}>{label}</Text>
          </>
        )}
      </Pressable>
    );
  };

  return (
    <View style={styles.buttons}>
      {button('google')}
      {button('apple')}
    </View>
  );
}

const styles = themedStyles(() => ({
  buttons: { alignSelf: 'stretch', gap: spacing.md },
  button: {
    alignItems: 'center',
    borderRadius: radii.lg,
    borderWidth: 1,
    flexDirection: 'row',
    justifyContent: 'center',
    minHeight: Math.max(BUTTON_HEIGHT, minTouchTarget),
    paddingHorizontal: spacing.lg,
  },
  disabled: { opacity: 0.45 },
  // The Apple mark brings its own padding; Google asks for 10 between the "G" and the title.
  googleLogo: { height: 20, marginEnd: 10, width: 20 },
  label: { flexShrink: 1, fontSize: 18, fontWeight: '600', textAlign: 'center' },
}));
