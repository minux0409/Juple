'use client';

import { useRef, useState } from 'react';
import { shareableLinkText, shareLinkText } from '../../lib/linkSharing';
import type { AppDictionary } from '../../lib/appI18n';
import { Modal } from './Modal';
import styles from './app.module.css';

/** External compose choices stay available even when a browser exposes a non-functional native share implementation. */
export function useLinkShare(dictionary: AppDictionary) {
  const [text, setText] = useState<string | null>(null);
  const sending = useRef(false);
  const share = (urls: readonly (string | null | undefined)[]) => {
    const payload = shareableLinkText(urls);
    if (payload) setText(payload);
  };
  const nativeShare = async () => {
    if (!text || sending.current) return;
    sending.current = true;
    try {
      const result = await shareLinkText(text, navigator.share?.bind(navigator));
      if (result === 'shared') setText(null);
      // Cancellation and unsupported native sharing leave the compose choices open, with no false error or copy-only fallback.
    } finally { sending.current = false; }
  };
  const dialog = text ? (
    <Modal open title={dictionary.selectionShareLinks} closeLabel={dictionary.close} onClose={() => setText(null)}>
      <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }} dir="auto">{text}</p>
      <div className={styles.headerActions}>
        {typeof navigator.share === 'function' ? <button className={styles.settingsAction} type="button" onClick={() => void nativeShare()}>{dictionary.shareAction}</button> : null}
        <a className={styles.settingsAction} href={`mailto:?body=${encodeURIComponent(text)}`}>{dictionary.shareEmail}</a>
        <a className={styles.settingsAction} href={`https://wa.me/?text=${encodeURIComponent(text)}`} target="_blank" rel="noopener noreferrer">WhatsApp</a>
      </div>
    </Modal>
  ) : null;
  return { share, dialog };
}
