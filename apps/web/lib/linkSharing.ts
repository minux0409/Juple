import { isSafeHttpUrl } from './savedLinks.ts';
export function shareableLinkText(urls: readonly (string | null | undefined)[]): string {
  return [...new Set(urls.filter((url): url is string => typeof url === 'string' && isSafeHttpUrl(url)))].join('\n');
}
export async function shareLinkText(text: string, share: ((data: ShareData) => Promise<void>) | undefined): Promise<'shared' | 'canceled' | 'fallback'> {
  if (!text || !share) return 'fallback';
  try { await share({ text }); return 'shared'; }
  catch (error) { return error instanceof Error && error.name === 'AbortError' ? 'canceled' : 'fallback'; }
}
