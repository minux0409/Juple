'use client';

import { useCallback } from 'react';
import { recordLinkOpened } from '../../lib/recentLinks';
import { useSignedInApp } from './AppRoot';

/**
 * The one way a screen notes "the person opened this saved link's original page" (see recordLinkOpened): returns a stable function of the
 * link's item id. Every place that opens a saved link outside Juple uses it, so no screen has its own copy of the rule.
 */
export function useLinkOpenRecorder(): (itemId: number) => void {
  const { api } = useSignedInApp();
  return useCallback((itemId: number) => void recordLinkOpened(api, itemId), [api]);
}
