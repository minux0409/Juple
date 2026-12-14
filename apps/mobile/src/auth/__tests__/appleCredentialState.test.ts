import { isAppleCredentialGone, onAppleCredentialRevoked } from '../appleCredentialState';
import NativeAppleSignInIOS from '../../share/specs/NativeAppleSignInIOS';
import { loadAuthSession } from '../session/authSessionStorage';
import { isJupleSignIn } from '../signInMode';

jest.mock('../../share/specs/NativeAppleSignInIOS', () => ({
  __esModule: true,
  default: { getCredentialState: jest.fn(), onCredentialRevoked: jest.fn() },
}));
jest.mock('../session/authSessionStorage', () => ({ loadAuthSession: jest.fn() }));
jest.mock('../signInMode', () => ({ isJupleSignIn: jest.fn() }));

const native = () => jest.mocked(NativeAppleSignInIOS!);
const apple = { refreshToken: 'r', provider: 'apple' as const, appleUserId: 'apple-user' };

beforeEach(() => {
  jest.resetAllMocks();
  jest.mocked(isJupleSignIn).mockReturnValue(true);
  jest.mocked(loadAuthSession).mockResolvedValue(apple);
});

test.each(['revoked', 'notFound'])('%s ends the sign-in', async state => {
  native().getCredentialState.mockResolvedValue(state);

  expect(await isAppleCredentialGone()).toBe(true);
  expect(native().getCredentialState).toHaveBeenCalledWith('apple-user');
});

test.each(['authorized', 'transferred', 'unknown'])('%s keeps the person signed in', async state => {
  native().getCredentialState.mockResolvedValue(state);

  expect(await isAppleCredentialGone()).toBe(false);
});

test('an error from iOS keeps the person signed in', async () => {
  native().getCredentialState.mockRejectedValue(new Error('no answer'));

  expect(await isAppleCredentialGone()).toBe(false);
});

test.each([
  ['a Google session', { refreshToken: 'r', provider: 'google' as const }],
  ['an Apple session from the browser', { refreshToken: 'r', provider: 'apple' as const }],
  ['no session', null],
])('%s is never asked about', async (_name, session) => {
  jest.mocked(loadAuthSession).mockResolvedValue(session);

  expect(await isAppleCredentialGone()).toBe(false);
  expect(native().getCredentialState).not.toHaveBeenCalled();
});

test('an answer about a session that was replaced meanwhile is dropped', async () => {
  native().getCredentialState.mockResolvedValue('revoked');
  jest.mocked(loadAuthSession).mockResolvedValueOnce(apple).mockResolvedValue({ refreshToken: 'r2', provider: 'google' });

  expect(await isAppleCredentialGone()).toBe(false);
});

test('an Entra build never asks', async () => {
  jest.mocked(isJupleSignIn).mockReturnValue(false);

  expect(await isAppleCredentialGone()).toBe(false);
  expect(loadAuthSession).not.toHaveBeenCalled();
});

test('the revocation notice is passed on until unsubscribed', () => {
  const remove = jest.fn();
  native().onCredentialRevoked.mockReturnValue({ remove } as never);
  const listener = jest.fn();

  const stop = onAppleCredentialRevoked(listener);

  expect(native().onCredentialRevoked).toHaveBeenCalledWith(listener);
  stop();
  expect(remove).toHaveBeenCalled();
});
