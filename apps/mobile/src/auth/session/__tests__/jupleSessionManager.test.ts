import { refreshJupleSession } from '../../jupleAuthClient';
import { loadAuthSession, saveAuthSession } from '../authSessionStorage';
import { clearShareExtensionSession, ensureJupleShareSession } from '../../../share/shareExtensionSession';

jest.mock('../../signInMode', () => ({ isJupleSignIn: () => true }));
jest.mock('../../jupleAuthClient', () => ({ refreshJupleSession: jest.fn() }));
jest.mock('../../entraAuthClient', () => ({
  refreshEntraSession: jest.fn(),
  isEntraSessionInvalidError: (error: { code?: string } | undefined) => error?.code === 'invalid_grant',
  EntraAuthError: class EntraAuthError extends Error {
    cause: unknown;
    constructor(message: string, cause?: unknown) { super(message); this.cause = cause; }
  },
}));
jest.mock('../authSessionStorage', () => ({
  saveAuthSession: jest.fn().mockResolvedValue(undefined),
  loadAuthSession: jest.fn(),
  clearAuthSession: jest.fn().mockResolvedValue(undefined),
}));
jest.mock('../../../share/shareExtensionSession', () => ({
  clearShareExtensionSession: jest.fn(() => Promise.resolve()),
  ensureJupleShareSession: jest.fn(() => Promise.resolve()),
}));

type Manager = typeof import('../authSessionManager');
let manager: Manager;
beforeEach(() => {
  jest.clearAllMocks();
  jest.isolateModules(() => {
    manager = require('../authSessionManager');
  });
  jest.mocked(loadAuthSession).mockResolvedValue({ refreshToken: 'stored', provider: 'google' });
});

const FUTURE = '2099-01-01T00:00:00Z';
const rotated = { accessToken: 'access', accessTokenExpirationDate: FUTURE, refreshToken: 'rotated' };
// The manager runs in an isolated module registry, so the error is shaped, not constructed from its class.
const ended = () => Object.assign(new Error('ended'), { code: 'invalid_grant' });

it('concurrent callers share one refresh, and the rotated token keeps its provider', async () => {
  jest.mocked(refreshJupleSession).mockResolvedValue(rotated);
  await expect(Promise.all([manager.getValidAccessToken(), manager.getValidAccessToken(), manager.getValidAccessToken()]))
    .resolves.toEqual(['access', 'access', 'access']);
  expect(refreshJupleSession).toHaveBeenCalledTimes(1);
  expect(saveAuthSession).toHaveBeenCalledWith({ refreshToken: 'rotated', provider: 'google' });
  expect(ensureJupleShareSession).toHaveBeenCalledWith('access');
});

it('an ended session is dropped and reported', async () => {
  jest.mocked(refreshJupleSession).mockRejectedValue(ended());
  const listener = jest.fn();
  manager.onSessionInvalidated(listener);
  await expect(manager.getValidAccessToken()).rejects.toThrow();
  expect(listener).toHaveBeenCalledTimes(1);
});

it('a session ended by a re-authentication still on screen is not reported', async () => {
  jest.mocked(refreshJupleSession).mockRejectedValue(ended());
  const listener = jest.fn();
  manager.onSessionInvalidated(listener);
  await manager.runInteractiveSignIn(async () => {
    await expect(manager.getValidAccessToken()).rejects.toThrow();
  });
  expect(listener).not.toHaveBeenCalled();
});

it('a new sign-in replaces the Share extension session with one of its own', async () => {
  await manager.saveAuthorizedSession({ ...rotated, provider: 'apple' });
  expect(clearShareExtensionSession).toHaveBeenCalled();
  expect(ensureJupleShareSession).toHaveBeenCalledWith('access');
});
