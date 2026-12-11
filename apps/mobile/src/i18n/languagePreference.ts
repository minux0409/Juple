import AsyncStorage from '@react-native-async-storage/async-storage';
import { I18nManager } from 'react-native';
import NativeIncomingShareIOS from '../share/specs/NativeIncomingShareIOS';
import i18n, {
  SUPPORTED_LANGUAGES,
  isRtlLanguage,
  resolveSystemLanguage,
  type SupportedLanguage,
} from './index';

/** "system" always re-resolves the device locale at read time - it is never frozen at the moment it was selected. */
export const LANGUAGE_PREFERENCES = ['system', ...SUPPORTED_LANGUAGES] as const;
export type LanguagePreference = (typeof LANGUAGE_PREFERENCES)[number];

const STORAGE_KEY = 'juple.languagePreference';

function isLanguagePreference(value: string): value is LanguagePreference {
  return (LANGUAGE_PREFERENCES as readonly string[]).includes(value);
}

export function resolveLanguageForPreference(preference: LanguagePreference): SupportedLanguage {
  return preference === 'system' ? resolveSystemLanguage() : preference;
}

/** Defaults to "system" - a storage read failure must not crash startup, "system" is the same safe default i18n/index.ts already uses. */
export async function loadLanguagePreference(): Promise<LanguagePreference> {
  return (await readLanguagePreference()) ?? 'system';
}

/** Null when storage could not be read - which says nothing about what the person chose. */
async function readLanguagePreference(): Promise<LanguagePreference | null> {
  try {
    const stored = await AsyncStorage.getItem(STORAGE_KEY);
    return stored && isLanguagePreference(stored) ? stored : 'system';
  } catch {
    return null;
  }
}

export async function saveLanguagePreference(preference: LanguagePreference): Promise<void> {
  await AsyncStorage.setItem(STORAGE_KEY, preference);
  // Awaited: "system" is resolved right after this from the device's languages, which still include the language Juple had set
  // as the app's iOS language until the native side removed it (an Arabic device resolved English).
  await mirrorToNative(preference);
}

/**
 * iOS only: the Share extension is another process and cannot read AsyncStorage, and the app's own iOS language (natural
 * text alignment, the native RTL flag, system prompts - from the next launch) must be the chosen one too. "system" is not
 * mirrored as a language: the device decides again. Never rejects - a failure leaves the previous values in place.
 */
async function mirrorToNative(preference: LanguagePreference): Promise<void> {
  await NativeIncomingShareIOS?.setAppLanguage(preference === 'system' ? '' : preference).catch(() => undefined);
}

/**
 * Keeps RN's native RTL flag in line with the given language for the NEXT cold launch. Per React
 * Native's own documented I18nManager behavior (see https://reactnative.dev/docs/i18nmanager),
 * forceRTL() never affects the running process, so the app never relies on it for layout: the
 * running app follows the selected language immediately through LayoutDirectionRoot and the
 * NavigationContainer's `direction` (see layoutDirection.tsx), in both directions (Arabic → Korean
 * included) and without a restart.
 *
 * Both native switches follow the language. The native flag is "forced, or allowed and the app's own
 * iOS language / the device language is RTL", so allowRTL(true) alone made an English Juple on an
 * Arabic device (iOS now has an Arabic localization) launch with the flag on - React Native then swaps
 * every physical left/right style and the layout disagreed with the language. allowRTL(false) for a
 * left-to-right language keeps the device out of it; forceRTL(true) for a right-to-left one does not
 * depend on it.
 *
 * Returns whether the native flag had to change (i.e. it differed from the target language).
 */
export function syncRtlLayoutDirection(language: SupportedLanguage): boolean {
  const wasRTL = I18nManager.isRTL;
  const desiredIsRTL = isRtlLanguage(language);
  I18nManager.allowRTL(desiredIsRTL);
  I18nManager.forceRTL(desiredIsRTL);
  return wasRTL !== desiredIsRTL;
}

/**
 * Restores the persisted preference and applies it to the live i18n instance if it differs from
 * the language i18n/index.ts already resolved synchronously at module load (which assumes
 * "system"). Called once during app bootstrap, before RootStack/SignInScreen ever render - see
 * App.tsx - so there is no frame where already-mounted screens show one language and then jump to
 * another.
 */
export async function applyStoredLanguagePreference(): Promise<void> {
  const stored = await readLanguagePreference();
  // Also on every launch: an update brings the extension and the app's iOS language a choice made before they could be told
  // (that launch itself still starts with the old one). A failed read mirrors nothing, so both keep what they already have.
  if (stored !== null) {
    await mirrorToNative(stored);
  }
  // After the mirror, so "system" never reads a language Juple itself had set for this app.
  const language = resolveLanguageForPreference(stored ?? 'system');
  if (i18n.language !== language) {
    await i18n.changeLanguage(language);
  }
  // Runs on every launch, not just when the language changed this call - it also self-corrects
  // the native RTL flag on a fresh install/relaunch where the device's own OS-level RTL setting
  // (independent of this preference) may already differ from the resolved language's direction.
  syncRtlLayoutDirection(language);
}
