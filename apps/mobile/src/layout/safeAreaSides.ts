import { createContext, useContext } from 'react';
import { useWindowDimensions } from 'react-native';
import { SafeAreaFrameContext, SafeAreaInsetsContext, type EdgeInsets, type Rect } from 'react-native-safe-area-context';
import { useLayoutDirection, type LayoutDirection } from '../i18n/layoutDirection';

export interface SideInsets {
  readonly left: number;
  readonly right: number;
}

const NO_SIDE_INSETS: SideInsets = { left: 0, right: 0 };

/** The provider's context, or an empty one where the library is mocked without it (component tests) - never a crash. */
const InsetsContext = SafeAreaInsetsContext ?? createContext<EdgeInsets | null>(null);
const FrameContext = SafeAreaFrameContext ?? createContext<Rect | null>(null);

/**
 * The window's left / right safe-area insets - what the system reserves along a side edge. They are 0 on phones in portrait; iPhone
 * Duo (iOS 27.1 SDK) reports its status cluster and camera band along the right edge this way, folded and unfolded. Without a
 * SafeAreaProvider (isolated component tests) there is nothing reserved.
 */
export function useSideInsets(): SideInsets {
  const insets = useContext(InsetsContext);
  return insets ? { left: insets.left, right: insets.right } : NO_SIDE_INSETS;
}

/**
 * The part of each side inset that a horizontally centered surface of at most `maxWidth` actually overlaps - the padding its content
 * needs on that side. A sheet that spans the window takes the whole inset; one narrower than the window already ends inside it by
 * half the spare width and needs only the rest (often nothing), so its content is not pushed off-centre for no reason.
 */
export function centeredSurfaceSideInsets(windowWidth: number, maxWidth: number, insets: SideInsets): SideInsets {
  const width = Math.min(windowWidth, maxWidth);
  const gap = Math.max(0, (windowWidth - width) / 2);
  return { left: Math.max(0, insets.left - gap), right: Math.max(0, insets.right - gap) };
}

export interface SidePadding {
  readonly paddingStart: number;
  readonly paddingEnd: number;
}

/**
 * Padding that puts a PHYSICAL left / right amount (a safe-area inset, or an inset plus a margin) on that physical side in either
 * layout direction. React Native turns paddingLeft / paddingRight into start / end when the app was launched in a right-to-left
 * language (doLeftAndRightSwapInRTL; the native SafeAreaView's side padding included), so `paddingRight: insets.right` landed on the
 * LEFT in Arabic - on iPhone Duo the whole screen moved under the camera and status band on the right. Start / end are never swapped:
 * they follow the direction of the subtree (LayoutDirectionRoot), so choosing them from that direction is right whether the app was
 * launched in RTL or switched language in the running session.
 */
export function physicalSidePadding(direction: LayoutDirection, left: number, right: number): SidePadding {
  return direction === 'rtl' ? { paddingStart: right, paddingEnd: left } : { paddingStart: left, paddingEnd: right };
}

/** `physicalSidePadding` in the current layout direction. */
export function usePhysicalSidePadding(left: number, right: number): SidePadding {
  return physicalSidePadding(useLayoutDirection(), left, right);
}

export interface LayoutWindow {
  /** The app window's size. */
  readonly width: number;
  readonly height: number;
  /** The width the screens lay their content out in: the window less the side insets they pad by. */
  readonly contentWidth: number;
}

/**
 * The window size and the content width from ONE native event. The SafeAreaProvider reports its frame and its insets together, so a
 * fold, unfold or rotation changes both in the same render. useWindowDimensions() arrives on its own event, earlier: combined with
 * the insets it gave a moment with the new width and the old insets (iPhone Duo unfolding: 951pt wide, the right band not yet
 * reported), a column count for a width that never existed and a second regrouping right after. Without a provider (component
 * tests) the window and no insets.
 */
export function useLayoutWindow(): LayoutWindow {
  const window = useWindowDimensions();
  const frame = useContext(FrameContext);
  const insets = useContext(InsetsContext);
  if (frame && insets && frame.width > 0 && frame.height > 0) {
    return { width: frame.width, height: frame.height, contentWidth: frame.width - insets.left - insets.right };
  }
  return { width: window.width, height: window.height, contentWidth: window.width };
}
