import { createContext, useContext } from 'react';
import { StyleSheet, type StyleProp, type ViewStyle } from 'react-native';
import { useLayoutWindow } from './safeAreaSides';

/**
 * The width a grid's rows actually have, in points, provided by the screen (or list) that lays them out - so every cell is given a
 * NUMERIC width (row width / columns) instead of a percentage of its row.
 *
 * A percentage is resolved against the row's width at the moment the cell is laid out. When the window changes size (iPhone Duo folded
 * and unfolded, a rotation, a split-screen resize) the cells that were laid out against the old row width - rows regrouped for a new
 * column count, a list remounted while its tab was in the background - kept that old share: cards of two widths in one row, a grid
 * filling only part of the new width. A number changes with the layout value it is computed from, so every cell is laid out again.
 * Without a provider (a grid that is not inside one) the cells keep their percentage, as before.
 */
const GridRowWidthContext = createContext<number | null>(null);

export const GridRowWidthProvider = GridRowWidthContext.Provider;

export function useGridRowWidth(): number | null {
  return useContext(GridRowWidthContext);
}

/** One cell's width in a row of `rowWidth` split into `columns` equal cells (spacing lives inside the cell, as with the percentage). */
export function gridCellWidth(rowWidth: number, columns: number): number {
  return rowWidth / Math.max(1, columns);
}

/** A cell's flexBasis: its numeric width when the row width is known, the percentage share otherwise. */
export function gridCellBasis(rowWidth: number | null, columns: number): number | `${number}%` {
  return rowWidth === null ? `${100 / Math.max(1, columns)}%` : gridCellWidth(rowWidth, columns);
}

/** The left and right padding a list's content container style puts around its rows. */
export function horizontalPadding(style: StyleProp<ViewStyle>): number {
  const flat = StyleSheet.flatten(style) ?? {};
  const side = (edge: unknown, fallbacks: readonly unknown[]) => {
    for (const value of [edge, ...fallbacks]) {
      if (typeof value === 'number') {
        return value;
      }
    }
    return 0;
  };
  return side(flat.paddingLeft, [flat.paddingStart, flat.paddingHorizontal, flat.padding]) + side(flat.paddingRight, [flat.paddingEnd, flat.paddingHorizontal, flat.padding]);
}

/**
 * The row width of a full-screen list: the content width the screens lay out in (the window less the side safe-area insets, from the
 * same layout event the column counts come from) less the list's own content padding. Columns and cell widths therefore come from one
 * layout value and change together.
 */
export function useScreenGridRowWidth(contentContainerStyle: StyleProp<ViewStyle>): number {
  const { contentWidth } = useLayoutWindow();
  return Math.max(0, contentWidth - horizontalPadding(contentContainerStyle));
}
