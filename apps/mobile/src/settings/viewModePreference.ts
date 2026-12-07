import AsyncStorage from '@react-native-async-storage/async-storage';
import { useEffect, useState } from 'react';

export type ViewMode = 'list' | 'grid';
/** Saved-link browsing adds a third, image-only presentation (see SavedLinkImageTile) - only on the screens listed below. */
export type SavedLinkViewMode = ViewMode | 'image';
/** The deleted-links screen adds a compact 3-column grid; no other surface may store it. */
export type TrashViewMode = ViewMode | 'compact';
/** The Collections tab adds a large 2-column grid (picture, name, participants); no other surface may store it. */
export type CollectionViewMode = ViewMode | 'large';
export type ViewModePreferenceKey =
  | 'homeViewMode'
  | 'historyViewMode'
  | 'categoryViewMode'
  | 'categoryPickerViewMode'
  | 'replicatePickerViewMode'
  | 'collectionDetailsViewMode'
  | 'friendsViewMode'
  | 'participantViewMode'
  | 'trashViewMode';

/** Home, the Archive and Collection Details: the only surfaces whose stored preference may be 'image' (everywhere else it is unknown and falls back). */
type ImageViewModePreferenceKey = 'homeViewMode' | 'historyViewMode' | 'collectionDetailsViewMode';
const IMAGE_CAPABLE_KEYS: ReadonlySet<ViewModePreferenceKey> = new Set<ViewModePreferenceKey>(['homeViewMode', 'historyViewMode', 'collectionDetailsViewMode']);

const storageKey = (key: ViewModePreferenceKey) => `juple.${key}`;

/**
 * Screens that show the same thing in different places (Share status and the participants popup both
 * show the participants) must agree at once, even while both are mounted in the navigation stack -
 * so a change is also announced in memory to every other hook instance using the same key.
 */
type AnyViewMode = SavedLinkViewMode | TrashViewMode | CollectionViewMode;
const changeListeners = new Map<ViewModePreferenceKey, Set<(mode: AnyViewMode) => void>>();

export function useViewModePreference(key: ImageViewModePreferenceKey, defaultValue?: SavedLinkViewMode): { readonly viewMode: SavedLinkViewMode; readonly changeViewMode: (next: SavedLinkViewMode) => void };
export function useViewModePreference(key: 'trashViewMode', defaultValue?: TrashViewMode): { readonly viewMode: TrashViewMode; readonly changeViewMode: (next: TrashViewMode) => void };
export function useViewModePreference(key: 'categoryViewMode', defaultValue?: CollectionViewMode): { readonly viewMode: CollectionViewMode; readonly changeViewMode: (next: CollectionViewMode) => void };
export function useViewModePreference(key: ViewModePreferenceKey, defaultValue?: ViewMode): { readonly viewMode: ViewMode; readonly changeViewMode: (next: ViewMode) => void };
export function useViewModePreference(key: ViewModePreferenceKey, defaultValue: AnyViewMode = 'list'): { readonly viewMode: AnyViewMode; readonly changeViewMode: (next: never) => void } {
  const [viewMode, setViewMode] = useState<AnyViewMode>(defaultValue);

  useEffect(() => {
    let active = true;
    void AsyncStorage.getItem(storageKey(key)).then(value => {
      if (active && (value === 'list' || value === 'grid' || (value === 'image' && IMAGE_CAPABLE_KEYS.has(key)) || (value === 'compact' && key === 'trashViewMode') || (value === 'large' && key === 'categoryViewMode'))) {
        setViewMode(value);
      } else if (value !== null && value !== undefined) {
        // A value this build does not know - the retired 'calendar' view mode of an earlier Round 36 build (the date
        // is a filter now): fall back to List, and rewrite it so it never comes back.
        void AsyncStorage.setItem(storageKey(key), 'list').catch(() => undefined);
      }
    }).catch(() => undefined);
    return () => { active = false; };
  }, [key]);

  useEffect(() => {
    const listeners = changeListeners.get(key) ?? new Set();
    changeListeners.set(key, listeners);
    listeners.add(setViewMode);
    return () => { listeners.delete(setViewMode); };
  }, [key]);

  const changeViewMode = (next: AnyViewMode) => {
    setViewMode(next);
    changeListeners.get(key)?.forEach(listener => listener(next));
    void AsyncStorage.setItem(storageKey(key), next).catch(() => undefined);
  };

  return { viewMode, changeViewMode } as const;
}
