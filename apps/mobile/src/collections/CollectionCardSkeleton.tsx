import { useWindowDimensions, View } from 'react-native';
import { colors, radii, spacing, themedStyles } from '../theme/tokens';
import { COLLECTION_LARGE_PEOPLE, COLLECTION_LARGE_PICTURE_RADIUS, collectionLargeCardStyles, collectionLargeCellPadding } from './collectionLargeCard';

interface CollectionCardSkeletonProps {
  readonly variant: 'grid' | 'list' | 'large';
  /** 큰 그리드: the card's column of `columns` and its picture size (see collectionLargeCard; absent until the row is measured). */
  readonly large?: { readonly column: number; readonly columns: number; readonly pictureSize?: number };
  /** The grid cell's width share (e.g. '25%'), so a skeleton line matches the real grid exactly. */
  readonly gridBasis?: number | `${number}%`;
  readonly testID?: string;
}

/**
 * Where a Collection card is about to appear while its page loads - the same footprint as the
 * Collections grid tile (56dp icon + name) or list row (48dp icon + name), in plain placeholder
 * blocks. Static (no shimmer), cheap to render many of, and hidden from accessibility.
 */
export function CollectionCardSkeleton({ variant, gridBasis = '25%', large, testID }: CollectionCardSkeletonProps) {
  const { fontScale } = useWindowDimensions();
  if (variant === 'large') {
    const size = large?.pictureSize;
    // The real large card's frame (collectionLargeCardStyles): same cell, border, padding, picture and line heights.
    return (
      <View
        accessibilityElementsHidden
        importantForAccessibility="no-hide-descendants"
        style={[collectionLargeCardStyles.cell, { flexBasis: gridBasis, maxWidth: gridBasis }, large ? collectionLargeCellPadding(large.column, large.columns) : null]}
        testID={testID}
      >
        <View style={collectionLargeCardStyles.card}>
          <View style={[styles.largePicture, size === undefined ? styles.largePictureUnmeasured : { height: size, width: size }]} />
          <View style={[styles.line, collectionLargeCardStyles.name, styles.largeName, { height: 18 * fontScale }]} />
          <View style={[collectionLargeCardStyles.people, styles.largePeople]} />
        </View>
      </View>
    );
  }
  return variant === 'grid' ? (
    <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={[styles.gridCell, { flexBasis: gridBasis }]} testID={testID}>
      <View style={styles.gridIcon} />
      <View style={[styles.line, styles.gridLabel, { height: 12 * fontScale }]} />
    </View>
  ) : (
    <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.listRow} testID={testID}>
      <View style={styles.listIcon} />
      <View style={[styles.line, styles.listName, { height: 14 * fontScale }]} />
    </View>
  );
}

const styles = themedStyles(() => ({
  gridCell: { alignItems: 'center', paddingVertical: spacing.md },
  gridIcon: { backgroundColor: colors.surfaceMuted, borderRadius: radii.md + 4, height: 56, width: 56 },
  gridLabel: { marginTop: spacing.xs + 2, width: 56 },
  largePicture: { backgroundColor: colors.surfaceMuted, borderRadius: COLLECTION_LARGE_PICTURE_RADIUS },
  largePictureUnmeasured: { aspectRatio: 1, width: '100%' },
  largeName: { width: '60%' },
  // The people row's height (one avatar circle), so the skeleton line is as tall as the real cards.
  largePeople: { height: COLLECTION_LARGE_PEOPLE.rowHeight },
  line: { backgroundColor: colors.surfaceMuted, borderRadius: radii.sm },
  listRow: { alignItems: 'center', backgroundColor: colors.surface, borderRadius: radii.md, flexDirection: 'row', gap: spacing.md, marginBottom: spacing.sm, padding: spacing.sm },
  listIcon: { backgroundColor: colors.surfaceMuted, borderRadius: radii.md, height: 48, width: 48 },
  listName: { width: '50%' },
}));
