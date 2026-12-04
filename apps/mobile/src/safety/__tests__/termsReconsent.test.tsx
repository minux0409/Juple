/**
 * @format
 */
import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { ApiError } from '../../api/ApiError';
import { acceptTerms, getPublishedTerms, getTermsStatus } from '../safetyApi';
import { isTermsReconsentPending, reportTermsRequired } from '../termsGate';
import { useTermsOnboarding, type TermsOnboarding } from '../useTermsOnboarding';
import i18n from '../../i18n';

jest.mock('../safetyApi', () => ({ acceptTerms: jest.fn(), getPublishedTerms: jest.fn(), getTermsStatus: jest.fn() }));
const mockRequest = jest.fn();
jest.mock('../../api/useAuthenticatedApi', () => ({ useAuthenticatedApi: () => mockRequest }));

const status = (isAccepted: boolean) => ({ currentVersion: 'v2', acceptedVersion: isAccepted ? 'v2' : 'v1', isAccepted });

describe('mid-session re-consent', () => {
  let terms!: TermsOnboarding;
  function Harness() {
    terms = useTermsOnboarding(true);
    return null;
  }

  it('asks once for a burst of refusals, stays accepted underneath, and closes after the agreement', async () => {
    await i18n.changeLanguage('ko');
    jest.mocked(getTermsStatus).mockResolvedValueOnce(status(true)).mockResolvedValue(status(false));
    jest.mocked(getPublishedTerms).mockResolvedValue({ version: 'v2', contentHash: 'h', language: 'ko', requestedLanguage: 'ko', canAccept: true } as never);
    jest.mocked(acceptTerms).mockResolvedValue(status(true));
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<Harness />);
    });
    expect(terms.status).toBe('accepted');

    await act(async () => {
      reportTermsRequired();
      reportTermsRequired();
      reportTermsRequired();
    });
    expect(getTermsStatus).toHaveBeenCalledTimes(2);
    expect(terms.status).toBe('accepted');
    expect(terms.reconsent).toBe(true);
    expect(isTermsReconsentPending()).toBe(true);

    await act(async () => {
      reportTermsRequired();
    });
    expect(getTermsStatus).toHaveBeenCalledTimes(2);

    await act(async () => {
      await terms.accept();
    });
    expect(terms.reconsent).toBe(false);
    expect(isTermsReconsentPending()).toBe(false);
    expect(acceptTerms).toHaveBeenCalledTimes(1);
    await act(async () => renderer.unmount());
  });

  it('a failed check changes nothing on screen', async () => {
    jest.mocked(getTermsStatus).mockReset().mockResolvedValueOnce(status(true)).mockRejectedValue(new ApiError('unavailable'));
    let renderer!: ReactTestRenderer.ReactTestRenderer;
    await act(async () => {
      renderer = ReactTestRenderer.create(<Harness />);
    });
    await act(async () => {
      reportTermsRequired();
    });
    expect(terms.status).toBe('accepted');
    expect(terms.reconsent).toBe(false);
    await act(async () => renderer.unmount());
  });
});
