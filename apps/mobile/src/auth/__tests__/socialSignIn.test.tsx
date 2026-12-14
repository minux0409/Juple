import ReactTestRenderer, { act } from 'react-test-renderer';
import i18n, { SUPPORTED_LANGUAGES } from '../../i18n';
import { SignInScreen } from '../../screens/SignInScreen';
import { ThemedTextInput } from '../../components/ThemedTextInput';

const mockSignIn = jest.fn(async () => undefined);
let mockAuth = { signIn: mockSignIn, isSigningIn: false, error: null as string | null };
let mockJuple = true;
jest.mock('../AuthContext', () => ({ useAuth: () => mockAuth }));
jest.mock('../signInMode', () => ({ isJupleSignIn: () => mockJuple }));

beforeEach(() => {
  jest.clearAllMocks();
  mockAuth = { signIn: mockSignIn, isSigningIn: false, error: null };
  mockJuple = true;
});

async function mount() {
  let renderer!: ReactTestRenderer.ReactTestRenderer;
  await act(async () => { renderer = ReactTestRenderer.create(<SignInScreen />); });
  return renderer;
}
const byId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(node => node.props.testID === id && typeof node.props.onPress === 'function');

it('offers only Google and Apple - no e-mail, password or separate sign-up', async () => {
  const r = await mount();
  await act(async () => { byId(r, 'sign-in-google')[0].props.onPress(); });
  await act(async () => { byId(r, 'sign-in-apple')[0].props.onPress(); });
  expect(mockSignIn.mock.calls).toEqual([['google'], ['apple']]);
  expect(r.root.findAllByType(ThemedTextInput)).toHaveLength(0);
  expect(JSON.stringify(r.toJSON())).not.toContain(i18n.t('auth.signIn'));
  await act(async () => r.unmount());
});

it('disables both while one sign-in runs', async () => {
  mockAuth = { ...mockAuth, isSigningIn: true };
  const r = await mount();
  expect(byId(r, 'sign-in-google')[0].props.disabled).toBe(true);
  expect(byId(r, 'sign-in-apple')[0].props.disabled).toBe(true);
  await act(async () => r.unmount());
});

it('keeps the Entra button while the build has not switched', async () => {
  mockJuple = false;
  const r = await mount();
  expect(byId(r, 'sign-in-google')).toHaveLength(0);
  expect(JSON.stringify(r.toJSON())).toContain(i18n.t('auth.signIn'));
  await act(async () => r.unmount());
});

it.each(SUPPORTED_LANGUAGES)('%s has its own sign-in wording', language => {
  const t = i18n.getFixedT(language);
  for (const key of ['auth.continueWithGoogle', 'auth.continueWithApple', 'account.signInEmail']) {
    expect(i18n.exists(key, { lng: language, fallbackLng: [] })).toBe(true);
  }
  expect(t('auth.continueWithGoogle')).toContain('Google');
  expect(t('auth.continueWithApple')).toContain('Apple');
});
