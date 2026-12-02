import { gridCellBasis, gridCellWidth, horizontalPadding } from '../gridRowWidth';

describe('gridRowWidth', () => {
  it('splits the row into equal numeric cells', () => {
    // iPhone Duo unfolded, Archive: 951pt window - 84pt right band - 2 x 24pt list padding = 819pt, 4 columns.
    expect(gridCellWidth(819, 4)).toBe(204.75);
    // Folded: 466 - 84 - 48 = 334pt, 2 columns.
    expect(gridCellWidth(334, 2)).toBe(167);
  });

  it('keeps the percentage share until the row width is known', () => {
    expect(gridCellBasis(null, 4)).toBe('25%');
    expect(gridCellBasis(null, 2)).toBe('50%');
    expect(gridCellBasis(819, 4)).toBe(204.75);
  });

  it('reads the horizontal padding from the most specific edge a content style sets', () => {
    expect(horizontalPadding({ paddingHorizontal: 24 })).toBe(48);
    expect(horizontalPadding([{ padding: 10 }, { paddingLeft: 4 }])).toBe(14);
    expect(horizontalPadding({ paddingStart: 8, paddingEnd: 12 })).toBe(20);
    expect(horizontalPadding(undefined)).toBe(0);
  });
});
