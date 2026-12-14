import ReactTestRenderer, { act } from 'react-test-renderer';
import { Keyboard, KeyboardAvoidingView, Platform, StyleSheet, Text, TextInput, View } from 'react-native';
import { KeyboardSafeView } from '../KeyboardSafeView';

/**
 * Structure only: Jest cannot show a keyboard. What this proves is the pattern every TextInput holder uses
 * (see the round's device checklist for the real behavior on Samsung Android 16 and Android 8.1).
 */
describe('KeyboardSafeView', () => {
  afterEach(() => jest.restoreAllMocks());

  const render = (element: React.ReactElement) => {
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      renderer = ReactTestRenderer.create(element);
    });
    return renderer;
  };

  it('avoids the keyboard with padding on Android (every API level, API 27 included)', () => {
    jest.replaceProperty(Platform, 'OS', 'android');
    const renderer = render(<KeyboardSafeView><TextInput /></KeyboardSafeView>);

    const avoiding = renderer.root.findByType(KeyboardAvoidingView);
    expect(avoiding.props.behavior).toBe('padding');
    expect(avoiding.props.enabled).toBe(true);
    expect(StyleSheet.flatten(avoiding.props.style)).toMatchObject({ flex: 1 });
    expect(renderer.root.findAllByType(TextInput)).toHaveLength(1);
  });

  it('on iOS avoids only a keyboard with a real height (folding iPhone Duo posts zero-height ones)', () => {
    jest.replaceProperty(Platform, 'OS', 'ios');
    const listeners = new Map<string, (event: { endCoordinates: { height: number } }) => void>();
    jest.spyOn(Keyboard, 'addListener').mockImplementation(((name: string, listener: (event: { endCoordinates: { height: number } }) => void) => {
      listeners.set(name, listener);
      return { remove: () => listeners.delete(name) };
    }) as never);
    const renderer = render(<KeyboardSafeView><TextInput /></KeyboardSafeView>);
    const avoidanceEnabled = () => renderer.root.findByType(KeyboardAvoidingView).props.enabled;

    expect(avoidanceEnabled()).toBe(false);
    act(() => listeners.get('keyboardWillShow')?.({ endCoordinates: { height: 0 } }));
    expect(avoidanceEnabled()).toBe(false);
    act(() => listeners.get('keyboardWillShow')?.({ endCoordinates: { height: 300 } }));
    expect(avoidanceEnabled()).toBe(true);
    act(() => listeners.get('keyboardWillHide')?.({ endCoordinates: { height: 0 } }));
    expect(avoidanceEnabled()).toBe(false);
  });

  it('keeps the container\'s own style (padding, alignment) on an inner view, because the padding avoidance replaces the outer view\'s bottom padding', () => {
    const renderer = render(
      <KeyboardSafeView style={{ backgroundColor: 'rgba(0,0,0,0.4)', justifyContent: 'center', paddingBottom: 34, paddingTop: 24 }} testID="frame">
        <Text>content</Text>
      </KeyboardSafeView>,
    );

    const outer = StyleSheet.flatten(renderer.root.findByType(KeyboardAvoidingView).props.style);
    expect(outer.backgroundColor).toBe('rgba(0,0,0,0.4)');
    expect(outer.paddingBottom).toBeUndefined();
    const innerHost = renderer.root.findAll(node => typeof node.type === 'string' && node.props.testID === 'frame')[0];
    const inner = StyleSheet.flatten(innerHost.props.style);
    expect(inner).toMatchObject({ flex: 1, justifyContent: 'center', paddingBottom: 34, paddingTop: 24 });
    expect(inner.backgroundColor).toBeUndefined();
  });

  it('can be switched off while nothing takes input (a plain view then)', () => {
    const renderer = render(<KeyboardSafeView enabled={false}><View /></KeyboardSafeView>);

    expect(renderer.root.findByType(KeyboardAvoidingView).props.enabled).toBe(false);
  });
});
