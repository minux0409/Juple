import type { ReactNode } from 'react';
import { ActivityIndicator, Text, View } from 'react-native';
import { Pressable } from './Pressable';
import { ItemRepresentativeThumbnail } from '../images/ItemRepresentativeThumbnail';
import type { ItemHistoryEntry } from '../items/api/itemsApi';
import { resolveEffectiveThumbnail } from '../items/resolveEffectiveThumbnailUrl';
import { imageCacheKey } from '../images/stableImageUri';
import { useTranslation } from 'react-i18next';
import { resolveSavedLinkDisplayTitle } from '../items/savedLinkPrimaryText';
import { colors, ltrTextStyle, radii, spacing, themedStyles } from '../theme/tokens';
import { MoreIcon } from '../icons/MoreIcon';
import { SiteIcon } from '../icons/SiteIcon';
import { resolveSiteInfo } from '../items/resolveSiteInfo';
import { OpenOriginalLinkButton } from './OpenOriginalLinkButton';
import type { ItemAdderDisplay } from '../collections/itemAdder';
import { SavedLinkMetaRow, type SavedLinkDateDisplayMode } from './SavedLinkMetaRow';
import { LockIcon } from '../icons/LockIcon';
import { CopyLinkButton } from './CopyLinkButton';

interface SavedLinkRowProps {
  readonly item: ItemHistoryEntry;
  readonly isActionInFlight: boolean;
  /** 'time' (default) or 'dateTime' - see SavedLinkDateDisplayMode. */
  readonly dateDisplayMode?: SavedLinkDateDisplayMode;
  /**
   * When true, the thumbnail uses the full cover/preview/first-image priority (see
   * resolveEffectiveThumbnailUrl) instead of only the first-uploaded image. Opt-in and defaults to
   * false so History (DateHistoryScreen) keeps its existing thumbnail behavior unchanged - only
   * Home (DailyInboxScreen) passes true. This is intentionally a minimal presentation flag rather
   * than a History redesign.
   */
  readonly preferEffectiveThumbnail?: boolean;
  readonly trailingAction?: { readonly accessibilityLabel: string; readonly onPress: () => void };
  /**
   * 바로가기: opens the saved original page from a button at the row's end (never Item Details). Given only where the row is a real
   * link list (Home, History, a Collection) - not in a selection, Trash or for a locked link, which never shows it.
   */
  readonly onOpenOriginal?: () => void;
  /** Draw the item's time on the meta line. Off: a saved link's time is shown in Item Details only (Trash: its deleted time). */
  readonly showTime?: boolean;
  /** Who added the link inside a shared Collection (see SavedLinkMetaRow) - omitted everywhere else. */
  readonly addedBy?: ItemAdderDisplay | null;
  /**
   * A shared link's reaction chips: on the same row as the adder's avatar, at its end; with no adder
   * to sit beside they go under the time line. Omitted (nothing drawn) otherwise.
   */
  readonly reactions?: ReactNode;
}

/**
 * Shared saved-link row content for Home and History (see DailyInboxScreen/DateHistoryScreen) -
 * both screens show the exact same item shape, so this is the one place that decides what's
 * primary vs secondary rather than each screen repeating its own (previously diverging) layout.
 *
 * Visual hierarchy, brightest/largest to most muted: title (or a domain fallback when there's no
 * title) -> memo, when present -> saved time + a small site icon. The raw URL is deliberately never
 * shown on this row at all (see SiteIcon.tsx/resolveSiteInfo.ts) - only savedLinkPrimaryText's own
 * hostname fallback ever surfaces as text, and only when there's no title.
 */
export function SavedLinkRow({
  item,
  isActionInFlight,
  dateDisplayMode = 'time',
  preferEffectiveThumbnail = false,
  trailingAction,
  onOpenOriginal,
  showTime = false,
  addedBy,
  reactions,
}: SavedLinkRowProps) {
  const { t } = useTranslation();
  if (item.isCollectionLocked) {
    // A link of a locked Collection, as the server sent it: redacted (no title, link, image or memo). The SAME row
    // geometry as any other link - a lock in the thumbnail slot, a fixed sentence as the title, only the saved time
    // (no site icon, which would tell the site).
    return (
      <View style={styles.row} testID="saved-link-locked">
        <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.lockedThumbnail} testID="saved-link-locked-thumbnail">
          <LockIcon color={colors.textSecondary} size={22} />
        </View>
        <View style={styles.textColumn}>
          <Text numberOfLines={2} style={styles.primaryText}>{t('item.lockedLinkPlaceholder')}</Text>
          <SavedLinkMetaRow dateDisplayMode={dateDisplayMode} savedAtUtc={item.savedAtUtc} showSiteIcon={false} showTime={showTime} style={styles.metaRow} url="" />
        </View>
      </View>
    );
  }
  const primaryText = resolveSavedLinkDisplayTitle(item.title, item.url, t);
  const thumbnail = preferEffectiveThumbnail
    ? resolveEffectiveThumbnail(item)
    : {
        url: item.representativeImage?.readUrl ?? null,
        cacheKey: item.representativeImage ? imageCacheKey(item.representativeImage.id, 'main') : null,
      };

  return (
    <View style={styles.row}>
      <View style={styles.thumbnailWrapper}>
        {/* The media slot is always there: without a picture the site's badge sits in the same 60 x 60 square (as the Grid card does and the
            Web's link rows do), so the text column never moves under a selection mark. */}
        <ItemRepresentativeThumbnail cacheKey={thumbnail.cacheKey} fallback={<SiteIcon siteId={resolveSiteInfo(item.url).id} size={28} />} imageUrl={thumbnail.url} />
        {isActionInFlight ? (
          <View style={styles.thumbnailOverlay}>
            <ActivityIndicator color={colors.onOverlay} size="small" />
          </View>
        ) : null}
      </View>
      <View style={styles.textColumn}>
        {/* primaryText is the user's own title (any language/direction - never forced) when one
            exists, otherwise a localized content label or hostname fallback (see
            savedLinkPrimaryText.ts) - only the hostname case is a technical identifier that needs
            LTR isolation so it never gets visually reordered inside an RTL row. */}
        <Text
          numberOfLines={2}
          style={[styles.primaryText, primaryText.isTechnicalIdentifier && ltrTextStyle]}
        >
          {primaryText.text}
        </Text>
        {item.memo ? (
          <Text numberOfLines={1} style={styles.memo}>
            {item.memo}
          </Text>
        ) : null}
        <SavedLinkMetaRow adderTrailing={reactions} addedBy={addedBy} dateDisplayMode={dateDisplayMode} savedAtUtc={item.savedAtUtc} showTime={showTime} style={styles.metaRow} url={item.url} />
        {addedBy ? null : reactions}
      </View>
      {/* 링크 복사 directly before 바로가기: two 44dp cells after the text column, which gives way (it is flex: 1, minWidth: 0). */}
      {onOpenOriginal ? <CopyLinkButton url={item.url} variant="row" /> : null}
      {onOpenOriginal ? <OpenOriginalLinkButton onPress={onOpenOriginal} variant="row" /> : null}
      {trailingAction ? <Pressable accessibilityLabel={trailingAction.accessibilityLabel} accessibilityRole="button" hitSlop={8} onPress={event => { event?.stopPropagation(); trailingAction.onPress(); }} style={styles.trailingAction}><MoreIcon color={colors.textSecondary} size={20} /></Pressable> : null}
    </View>
  );
}

const styles = themedStyles(() => ({
  row: {
    alignItems: 'center',
    flexDirection: 'row',
    paddingHorizontal: spacing.md,
    paddingVertical: spacing.md,
  },
  thumbnailWrapper: {
    position: 'relative',
  },
  thumbnailOverlay: {
    alignItems: 'center',
    backgroundColor: 'rgba(0, 0, 0, 0.35)',
    borderRadius: radii.md,
    bottom: 0,
    justifyContent: 'center',
    left: 0,
    position: 'absolute',
    right: 0,
    top: 0,
  },
  // The same box as ItemRepresentativeThumbnail (60 x 60, radius 14, 12 to the text), holding a lock instead of an image.
  lockedThumbnail: {
    alignItems: 'center',
    backgroundColor: colors.surfaceMuted,
    borderRadius: 14,
    height: 60,
    justifyContent: 'center',
    marginEnd: 12,
    width: 60,
  },
  textColumn: {
    flex: 1,
  },
  primaryText: {
    color: colors.textPrimary,
    fontSize: 15,
    fontWeight: '600',
    lineHeight: 20,
  },
  memo: {
    color: colors.textSecondary,
    fontSize: 13,
    fontStyle: 'italic',
    marginTop: 2,
  },
  // Outer spacing only - the time + site icon content rules live in SavedLinkMetaRow (shared with Grid).
  metaRow: {
    marginTop: 6,
  },
  trailingAction: { paddingStart: spacing.sm, paddingVertical: spacing.sm },
}));
