import { Platform } from 'react-native';
import * as Keychain from 'react-native-keychain';
import { clearAuthSession, loadAuthSession, saveAuthSession } from '../session/authSessionStorage';
import { clearShareExtensionSession, ensureJupleShareSession, mirrorShareExtensionSession } from '../../share/shareExtensionSession';
import { issueShareSessionToken } from '../jupleAuthClient';

jest.mock('react-native-keychain', () => ({
  setGenericPassword: jest.fn(() => Promise.resolve(true)),
  resetGenericPassword: jest.fn(() => Promise.resolve(true)),
  getGenericPassword: jest.fn(() => Promise.resolve(false)),
  ACCESSIBLE: { AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY: 'device-only' },
}));
jest.mock('../signInMode', () => ({ isJupleSignIn: () => true }));
jest.mock('../../api/apiConfig', () => ({ apiConfig: { baseUrl: 'https://api.example.test' } }));
jest.mock('../../config/publicWebConfig', () => ({ publicWebConfig: { host: 'web.example.test' } }));
jest.mock('../entraAuthConfig', () => ({ selectedEntraAuthConfig: { tokenEndpoint: 'https://entra.example.test', clientId: 'x', scopes: [] } }));
jest.mock('../jupleAuthClient', () => ({
  issueShareSessionToken: jest.fn(() => Promise.resolve('share-refresh')),
  jupleClientId: () => 'juple-ios',
  jupleTokenEndpoint: () => 'https://api.example.test/connect/token',
}));

const originalOS = Platform.OS;
const APP = 'com.juple.app.auth.juple';
const EXTENSION = 'com.juple.app.share-extension.session';
const services = (mock: jest.Mock) => mock.mock.calls.map(call => call[call.length - 1].service);

beforeEach(() => {
  jest.clearAllMocks();
  Object.defineProperty(Platform, 'OS', { value: 'ios', configurable: true });
});
afterAll(() => Object.defineProperty(Platform, 'OS', { value: originalOS, configurable: true }));

describe('Juple session storage', () => {
  it('keeps only the refresh token and provider, device-only, and never copies the app token to the extension', async () => {
    await saveAuthSession({ refreshToken: 'app-refresh', idToken: 'ignored', provider: 'apple' });
    const [, payload, options] = jest.mocked(Keychain.setGenericPassword).mock.calls[0];
    expect(JSON.parse(payload)).toEqual({ refreshToken: 'app-refresh', provider: 'apple' });
    expect(options).toEqual({ service: APP, accessible: 'device-only' });
    expect(Keychain.setGenericPassword).toHaveBeenCalledTimes(1);
  });

  it('keeps the Apple user identifier of a sheet sign-in with the session, and gives it back', async () => {
    await saveAuthSession({ refreshToken: 'app-refresh', provider: 'apple', appleUserId: 'apple-user' });
    const [, payload] = jest.mocked(Keychain.setGenericPassword).mock.calls[0];
    jest.mocked(Keychain.getGenericPassword).mockResolvedValueOnce({ password: payload } as never);
    await expect(loadAuthSession()).resolves.toEqual({ refreshToken: 'app-refresh', provider: 'apple', appleUserId: 'apple-user' });
  });

  it('removes a leftover Entra session and its extension copy after the update', async () => {
    jest.mocked(Keychain.getGenericPassword).mockImplementation(async options =>
      (options?.service === 'com.juple.app.auth.session' ? { password: '{"refreshToken":"entra"}' } : false) as never);
    await expect(loadAuthSession()).resolves.toBeNull();
    expect(services(jest.mocked(Keychain.resetGenericPassword))).toEqual(['com.juple.app.auth.session', EXTENSION]);
  });

  it('sign-out removes every session on the device', async () => {
    await clearAuthSession();
    expect(services(jest.mocked(Keychain.resetGenericPassword))).toEqual([APP, 'com.juple.app.auth.session', EXTENSION]);
  });
});

describe('the Share extension session (Juple)', () => {
  const stored = (refreshedAt: number) => ({ password: JSON.stringify({ version: 2, refreshToken: 'old', refreshedAt }) }) as never;

  it('is a separate restricted session in the App Group', async () => {
    jest.mocked(Keychain.getGenericPassword).mockResolvedValueOnce(false);
    await ensureJupleShareSession('app-access');
    expect(issueShareSessionToken).toHaveBeenCalledWith('app-access');
    const [, payload, options] = jest.mocked(Keychain.setGenericPassword).mock.calls[0];
    expect(JSON.parse(payload)).toMatchObject({ version: 2, refreshToken: 'share-refresh', clientId: 'juple-ios', scopes: [] });
    expect(options).toMatchObject({ service: EXTENSION, accessGroup: 'group.com.juple.app', accessible: 'device-only' });
  });

  it('keeps a recent one and replaces an old one', async () => {
    const now = Math.floor(Date.now() / 1000);
    jest.mocked(Keychain.getGenericPassword).mockResolvedValueOnce(stored(now - 60));
    await ensureJupleShareSession('app-access');
    expect(issueShareSessionToken).not.toHaveBeenCalled();
    jest.mocked(Keychain.getGenericPassword).mockResolvedValueOnce(stored(now - 40 * 24 * 60 * 60));
    await ensureJupleShareSession('app-access');
    expect(issueShareSessionToken).toHaveBeenCalledTimes(1);
  });

  it('a sign-out while it is being issued leaves nothing behind', async () => {
    let finish!: (token: string) => void;
    jest.mocked(issueShareSessionToken).mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
    const issuing = ensureJupleShareSession('app-access');
    await Promise.resolve();
    await Promise.resolve();
    await clearShareExtensionSession();
    finish('late');
    await issuing;
    expect(Keychain.setGenericPassword).not.toHaveBeenCalled();
  });

  it('does nothing on Android', async () => {
    Object.defineProperty(Platform, 'OS', { value: 'android', configurable: true });
    await ensureJupleShareSession('app-access');
    await mirrorShareExtensionSession('');
    expect(issueShareSessionToken).not.toHaveBeenCalled();
  });
});
