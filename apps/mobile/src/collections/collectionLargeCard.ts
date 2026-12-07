import { StyleSheet } from 'react-native';
import { GRID_CARD_PADDING_H, GRID_CELL_PADDING_H } from '../components/savedLinkLayout';
import { edgeAlignedCellPadding } from '../components/SavedLinkGridCard';
import { colors, radii, spacing, themedStyles } from '../theme/tokens';

/**
 * Geometry of the Collections tab's large cards (the third view). They use the 보관함 2-column link card's frame exactly: each card is
 * one cell of the responsive grid (2 on a phone) with the same edge-aligned cell padding (edgeAlignedCellPadding - the first card starts
 * at the row's start edge, the last ends at its end edge, one link-grid gap between cards), the same surface / hairline border / radius
 * frame and the same inner padding; inside it the picture is a square as wide as the card's content, like the link card's image area.
 * Kept here so the card and its loading skeleton are always the same size.
 */

/** The picture's corner radius - the link card's image area (SavedLinkGridCard styles.image). */
export const COLLECTION_LARGE_PICTURE_RADIUS = radii.md + 4;

/** Column `column`'s cell padding - the link grid's own rule. */
export function collectionLargeCellPadding(column: number, columns: number) {
  return edgeAlignedCellPadding(column, columns);
}

/**
 * The square picture of a large card in a row `rowWidth` wide split into `columns` cards: the cell's share of the row, less its
 * share of the gaps between cards, the card's border and its inner padding on both sides.
 */
export function collectionLargePictureSize(rowWidth: number, columns: number): number {
  const count = Math.max(1, columns);
  const gaps = (GRID_CELL_PADDING_H * 2 * (count - 1)) / count;
  const cardWidth = rowWidth / count - gaps;
  // Not rounded: the link card's image is exactly this wide (100% of the card's content), so the two land on the same pixels.
  return Math.max(48, cardWidth - GRID_CARD_PADDING_H * 2 - StyleSheet.hairlineWidth * 2);
}

/**
 * The people row of a large card - deliberately smaller than the shared ParticipantAvatarStack (28dp) used elsewhere, so the faces
 * read at about the size of the 14pt name above them: 16dp faces overlapping by 6dp, each on an 18dp card-coloured ring (1dp gap),
 * in a 20dp row. The crown, a missing photo's initial (UserAvatar: 0.42 x size) and "+N" follow the 16dp face.
 */
export const COLLECTION_LARGE_PEOPLE = {
  avatarSize: 16,
  circleSize: 18,
  overlap: 6,
  rowHeight: 20,
  /** OwnerCrown's glyph: its usual 0.42 x avatar would be 7dp; 8dp keeps the crown's points apart on screen. */
  crownGlyph: 8,
  /** "+N": the same type size as the initial in a 16dp face. */
  moreFontSize: 7,
} as const;

/** The frame shared by the large card and its skeleton - savedLinkGridLayout's cell gap and swipeContainer frame, plus SavedLinkGridCard's inner padding. */
export const collectionLargeCardStyles = themedStyles(() => ({
  cell: { marginBottom: spacing.sm },
  card: {
    backgroundColor: colors.surface,
    borderColor: colors.inputBorder,
    borderRadius: radii.lg,
    borderWidth: StyleSheet.hairlineWidth,
    flexGrow: 1,
    paddingHorizontal: GRID_CARD_PADDING_H,
    paddingVertical: spacing.sm,
  },
  picture: { position: 'relative' },
  // The whole card's press / selection layer, on the card's own rounded frame.
  cardLayer: { ...StyleSheet.absoluteFill, borderRadius: radii.lg },
  name: { marginTop: spacing.xs },
  people: { marginTop: spacing.xs },
}));
