import { Platform } from 'react-native';
import { authorize } from 'react-native-app-auth';
import NativeAppleSignInIOS from '../../share/specs/NativeAppleSignInIOS';
import {
  authorizeWithJuple,
  jupleSignInFailure,
  refreshJupleSession,
} from '../jupleAuthClient';
import { isUserCancelledSignIn } from '../signInErrors';
import { isEntraSessionInvalidError } from '../entraAuthClient';

jest.mock('react-native-app-auth', () => ({ authorize: jest.fn(), refresh: jest.fn(), logout: jest.fn() }));
jest.mock('../../api/apiConfig', () => ({ apiConfig: { baseUrl: 'https://api.example.test' } }));
jest.mock('../../api/apiClient', () => ({
  requestApi: jest.fn(async () => ({ status: 200, body: { nonce: 'nonce-1' } })),
}));
jest.mock('../../share/specs/NativeAppleSignInIOS', () => ({ __esModule: true, default: { signIn: jest.fn() } }));

const originalOS = Platform.OS;
const fetchMock = jest.fn();
const onOS = (os: string) => Object.defineProperty(Platform, 'OS', { value: os, configurable: true });
const answer = (status: number, body: object) => ({ status, json: async () => body });
const tokens = (suffix: string) => answer(200, { access_token: `access-${suffix}`, refresh_token: `refresh-${suffix}`, expires_in: 600 });
const sentForm = (call: number) => new URLSearchParams(fetchMock.mock.calls[call][1].body as string);

beforeEach(() => {
  jest.clearAllMocks();
  globalThis.fetch = fetchMock as never;
});
afterAll(() => onOS(originalOS));

describe('refreshing a Juple session', () => {
  const reread = jest.fn<Promise<string | null>, []>();

  it('rotates the refresh token', async () => {
    fetchMock.mockResolvedValueOnce(tokens('2'));
    await expect(refreshJupleSession('refresh-1', reread)).resolves.toMatchObject({ accessToken: 'access-2', refreshToken: 'refresh-2' });
    expect(sentForm(0).get('grant_type')).toBe('refresh_token');
    expect(sentForm(0).get('refresh_token')).toBe('refresh-1');
    expect(reread).not.toHaveBeenCalled();
  });

  it('on refresh_conflict tries the newly stored token once', async () => {
    fetchMock.mockResolvedValueOnce(answer(400, { error: 'invalid_grant', juple_reason: 'refresh_conflict' })).mockResolvedValueOnce(tokens('3'));
    reread.mockResolvedValueOnce('refresh-2');
    await expect(refreshJupleSession('refresh-1', reread)).resolves.toMatchObject({ refreshToken: 'refresh-3' });
    expect(sentForm(1).get('refresh_token')).toBe('refresh-2');
  });

  it('on refresh_conflict with nothing newer stored keeps the session and does not loop', async () => {
    fetchMock.mockResolvedValueOnce(answer(400, { error: 'invalid_grant', juple_reason: 'refresh_conflict' }));
    reread.mockResolvedValueOnce('refresh-1');
    const error = await refreshJupleSession('refresh-1', reread).catch(caught => caught);
    expect(isEntraSessionInvalidError(error.cause)).toBe(false);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('only session_ended ends the session', async () => {
    fetchMock.mockResolvedValueOnce(answer(400, { error: 'invalid_grant', juple_reason: 'session_ended' }));
    const ended = await refreshJupleSession('refresh-1', reread).catch(caught => caught);
    expect(isEntraSessionInvalidError(ended.cause)).toBe(true);
  });

  it.each([
    ['another 400', answer(400, { error: 'invalid_request' })],
    ['a bare invalid_grant', answer(400, { error: 'invalid_grant' })],
    ['429', answer(429, {})],
    ['500', answer(500, {})],
  ])('keeps the session on %s', async (_name, response) => {
    fetchMock.mockResolvedValueOnce(response);
    const error = await refreshJupleSession('refresh-1', reread).catch(caught => caught);
    expect(isEntraSessionInvalidError(error.cause)).toBe(false);
  });

  it('keeps the session when no answer arrives', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Network request failed'));
    const error = await refreshJupleSession('refresh-1', reread).catch(caught => caught);
    expect(isEntraSessionInvalidError(error.cause)).toBe(false);
  });
});

describe('signing in with Juple', () => {
  const browserResult = { accessToken: 'a', refreshToken: 'r', accessTokenExpirationDate: '2099-01-01T00:00:00Z' };

  it.each([
    ['android', 'google', 'juple-android'],
    ['android', 'apple', 'juple-android'],
    ['ios', 'google', 'juple-ios'],
  ] as const)('%s %s runs in the system browser with PKCE', async (os, provider, clientId) => {
    onOS(os);
    jest.mocked(authorize).mockResolvedValueOnce(browserResult as never);
    await authorizeWithJuple(provider);
    const config = jest.mocked(authorize).mock.calls[0][0] as unknown as Record<string, unknown>;
    expect(config).toMatchObject({ clientId, usePKCE: true, redirectUrl: 'com.juple.app.auth://oauthredirect' });
    expect(config.additionalParameters).toMatchObject({ provider });
    expect(config.clientSecret).toBeUndefined();
    // An https API is never reached insecurely (the exception is a debug build against a local http address).
    expect(config.dangerouslyAllowInsecureHttpRequests).toBeUndefined();
  });

  it('iOS Apple uses the system sheet with the server nonce, never the browser', async () => {
    onOS('ios');
    jest.mocked(NativeAppleSignInIOS!.signIn).mockResolvedValueOnce({ identityToken: 'identity', authorizationCode: 'code', user: 'apple-user' });
    fetchMock.mockResolvedValueOnce(tokens('apple'));
    await expect(authorizeWithJuple('apple', 'ticket-1')).resolves.toMatchObject({ refreshToken: 'refresh-apple', appleUserId: 'apple-user' });
    expect(NativeAppleSignInIOS!.signIn).toHaveBeenCalledWith('nonce-1');
    expect(authorize).not.toHaveBeenCalled();
    const form = sentForm(0);
    expect(form.get('grant_type')).toBe('urn:juple:grant:apple_native');
    expect(form.get('nonce')).toBe('nonce-1');
    expect(form.get('juple_reauth')).toBe('ticket-1');
  });

  it('a cancelled sheet or a cancel at the provider counts as a cancel', async () => {
    onOS('ios');
    jest.mocked(NativeAppleSignInIOS!.signIn).mockRejectedValueOnce(Object.assign(new Error('User cancelled flow'), { code: 'user_cancelled' }));
    expect(isUserCancelledSignIn(await authorizeWithJuple('apple').catch(caught => caught))).toBe(true);
    jest.mocked(authorize).mockRejectedValueOnce(Object.assign(new Error('access_denied'), { code: 'access_denied' }));
    expect(isUserCancelledSignIn(await authorizeWithJuple('google').catch(caught => caught))).toBe(true);
  });

  it('a re-authentication that came back as another account is recognised', async () => {
    onOS('android');
    jest.mocked(authorize).mockRejectedValueOnce(Object.assign(new Error('account_mismatch'), { code: 'access_denied' }));
    const error = await authorizeWithJuple('google', 'ticket-1').catch(caught => caught);
    expect(jupleSignInFailure(error)).toBe('accountMismatch');
    expect(isUserCancelledSignIn(error)).toBe(false);
  });
});
