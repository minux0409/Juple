import ReactTestRenderer, { act } from 'react-test-renderer';
import { I18nManager, StyleSheet } from 'react-native';
import Svg from 'react-native-svg';
import i18n from '../../i18n';
import { BackArrowIcon } from '../BackArrowIcon';

const isMirrored = (renderer: ReactTestRenderer.ReactTestRenderer) =>
  JSON.stringify(StyleSheet.flatten(renderer.root.findByType(Svg).props.style)?.transform ?? []) === JSON.stringify([{ scaleX: -1 }]);

describe('BackArrowIcon points by the app language, never by the native RTL flag', () => {
  const originalIsRTL = I18nManager.isRTL;

  afterEach(async () => {
    Object.defineProperty(I18nManager, 'isRTL', { configurable: true, value: originalIsRTL });
    await act(async () => {
      await i18n.changeLanguage('en');
    });
  });

  it('English on an Arabic device (native flag on): not mirrored', async () => {
    Object.defineProperty(I18nManager, 'isRTL', { configurable: true, value: true });
    await act(async () => {
      await i18n.changeLanguage('en');
    });
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<BackArrowIcon />);
    });
    expect(isMirrored(renderer)).toBe(false);
  });

  it('Arabic on a left-to-right device (native flag off): mirrored', async () => {
    Object.defineProperty(I18nManager, 'isRTL', { configurable: true, value: false });
    await act(async () => {
      await i18n.changeLanguage('ar');
    });
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<BackArrowIcon />);
    });
    expect(isMirrored(renderer)).toBe(true);
  });

  it('Arabic -> English -> Arabic in the same session flips the mounted arrow each time', async () => {
    await act(async () => {
      await i18n.changeLanguage('ar');
    });
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<BackArrowIcon />);
    });
    expect(isMirrored(renderer)).toBe(true);

    // The native flag keeps the launch's value for the rest of the process.
    Object.defineProperty(I18nManager, 'isRTL', { configurable: true, value: true });
    await act(async () => {
      await i18n.changeLanguage('en');
    });
    expect(isMirrored(renderer)).toBe(false);

    await act(async () => {
      await i18n.changeLanguage('ar');
    });
    expect(isMirrored(renderer)).toBe(true);
  });
});
