import { useCallback, useEffect, useRef, useState } from 'react';
import { useAuthenticatedApi } from '../api/useAuthenticatedApi';
import { getSupportInquiries, type SupportInquiry } from './api/supportInquiryApi';

export const SUPPORT_INQUIRY_PAGE_SIZE = 20;
/** The server's largest page: one quiet re-read can cover this many loaded rows. */
const SUPPORT_INQUIRY_MAX_PAGE_SIZE = 50;

/**
 * 문의내역: the signed-in user's inquiries, newest first, a page at a time. A failed FIRST load has nothing to show
 * (`loadError`, a full failure state); a failed refresh or next page keeps what is loaded (`noticeError`, a compact
 * retry row). Pages never repeat an inquiry, and one request is in flight at a time.
 */
export function useSupportInquiryHistory(enabled: boolean) {
  const request = useAuthenticatedApi();
  const [items, setItems] = useState<readonly SupportInquiry[]>([]);
  const [nextCursor, setNextCursor] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(false);
  const [isRefreshing, setIsRefreshing] = useState(false);
  const [isLoadingMore, setIsLoadingMore] = useState(false);
  const [loadError, setLoadError] = useState<unknown>(null);
  const [noticeError, setNoticeError] = useState(false);
  const hasLoadedRef = useRef(false);
  const requestIdRef = useRef(0);
  const loadingMoreRef = useRef(false);
  const loadingRef = useRef(false);
  const revalidatingRef = useRef(false);
  const itemsRef = useRef(items);
  itemsRef.current = items;

  const load = useCallback(
    async (mode: 'initial' | 'refresh') => {
      const requestId = ++requestIdRef.current;
      loadingRef.current = true;
      if (mode === 'refresh') {
        setIsRefreshing(true);
      } else {
        setIsLoading(true);
      }
      setLoadError(null);
      setNoticeError(false);
      try {
        const page = await getSupportInquiries(request, { limit: SUPPORT_INQUIRY_PAGE_SIZE });
        if (requestId !== requestIdRef.current) {
          return;
        }
        hasLoadedRef.current = true;
        setItems(page.items);
        setNextCursor(page.nextCursor);
      } catch (caught) {
        if (requestId !== requestIdRef.current) {
          return;
        }
        if (hasLoadedRef.current && itemsRef.current.length > 0) {
          setNoticeError(true);
        } else {
          setLoadError(caught);
        }
      } finally {
        if (requestId === requestIdRef.current) {
          loadingRef.current = false;
          setIsLoading(false);
          setIsRefreshing(false);
        }
      }
    },
    [request],
  );

  const loadMore = useCallback(async () => {
    if (!nextCursor || loadingMoreRef.current || isLoading || isRefreshing) {
      return;
    }
    const requestId = requestIdRef.current;
    loadingMoreRef.current = true;
    setIsLoadingMore(true);
    setNoticeError(false);
    try {
      const page = await getSupportInquiries(request, { cursor: nextCursor, limit: SUPPORT_INQUIRY_PAGE_SIZE });
      if (requestId !== requestIdRef.current) {
        return;
      }
      setItems(previous => {
        const seen = new Set(previous.map(entry => entry.inquiryId));
        return [...previous, ...page.items.filter(entry => !seen.has(entry.inquiryId))];
      });
      setNextCursor(page.nextCursor);
    } catch {
      if (requestId === requestIdRef.current) {
        setNoticeError(true);
      }
    } finally {
      loadingMoreRef.current = false;
      setIsLoadingMore(false);
    }
  }, [isLoading, isRefreshing, nextCursor, request]);

  /**
   * Re-reads what is already on screen, without a spinner, so an answer given meanwhile shows up. Nothing happens before
   * the first load or while another read is on its way; a failure keeps the list as it is. Rows loaded beyond the
   * re-read page stay, with their cursor.
   */
  const revalidate = useCallback(async () => {
    if (!hasLoadedRef.current || loadingRef.current || revalidatingRef.current || loadingMoreRef.current) {
      return;
    }
    const requestId = requestIdRef.current;
    revalidatingRef.current = true;
    try {
      const limit = Math.min(Math.max(itemsRef.current.length, SUPPORT_INQUIRY_PAGE_SIZE), SUPPORT_INQUIRY_MAX_PAGE_SIZE);
      const page = await getSupportInquiries(request, { limit });
      if (requestId !== requestIdRef.current) {
        return;
      }
      const seen = new Set(page.items.map(entry => entry.inquiryId));
      const older = itemsRef.current.filter(entry => !seen.has(entry.inquiryId));
      setItems([...page.items, ...older]);
      if (older.length === 0) {
        setNextCursor(page.nextCursor);
      }
      setLoadError(null);
    } catch {
      // Quiet: the list on screen is still valid; pull-to-refresh reports a failure.
    } finally {
      revalidatingRef.current = false;
    }
  }, [request]);

  // Loads the first time the tab is shown; later reads are asked for (pull, retry, a new inquiry, `revalidate`).
  useEffect(() => {
    if (enabled && !hasLoadedRef.current && requestIdRef.current === 0) {
      load('initial').catch(() => undefined);
    }
  }, [enabled, load]);

  /** A just-created inquiry goes to the top at once (and the list is refreshed behind it). */
  const prepend = useCallback((inquiry: SupportInquiry) => {
    hasLoadedRef.current = true;
    setItems(previous => [inquiry, ...previous.filter(entry => entry.inquiryId !== inquiry.inquiryId)]);
  }, []);

  const refresh = useCallback(() => load(hasLoadedRef.current ? 'refresh' : 'initial'), [load]);

  return { items, isLoading, isRefreshing, isLoadingMore, loadError, noticeError, hasMore: nextCursor !== null, refresh, revalidate, loadMore, prepend };
}
