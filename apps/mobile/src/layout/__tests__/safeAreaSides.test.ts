import { centeredSurfaceSideInsets, physicalSidePadding } from '../safeAreaSides';

describe('centeredSurfaceSideInsets', () => {
  it('gives a full-width surface the whole inset (iPhone Duo folded: 466pt window, 84pt right band)', () => {
    expect(centeredSurfaceSideInsets(466, 640, { left: 0, right: 84 })).toEqual({ left: 0, right: 84 });
  });

  it('gives nothing to a centered surface that already ends inside the band (iPhone Duo unfolded: 951pt window)', () => {
    expect(centeredSurfaceSideInsets(951, 640, { left: 0, right: 84 })).toEqual({ left: 0, right: 0 });
  });

  it('gives only the overlap when the spare width is smaller than the inset', () => {
    // 700pt window, 640pt surface: 30pt spare on each side, so 54 of the 84pt band is still under the surface.
    expect(centeredSurfaceSideInsets(700, 640, { left: 0, right: 84 })).toEqual({ left: 0, right: 54 });
  });

  it('changes nothing where no side is reserved', () => {
    expect(centeredSurfaceSideInsets(440, 640, { left: 0, right: 0 })).toEqual({ left: 0, right: 0 });
  });
});

describe('physicalSidePadding', () => {
  it('keeps the right band on the right in a left-to-right layout (start = left)', () => {
    expect(physicalSidePadding('ltr', 0, 84)).toEqual({ paddingStart: 0, paddingEnd: 84 });
  });

  it('keeps the right band on the right in a right-to-left layout (start = right), where a paddingRight would be swapped', () => {
    expect(physicalSidePadding('rtl', 0, 84)).toEqual({ paddingStart: 84, paddingEnd: 0 });
  });

  it('carries a margin added to each inset to the same physical side', () => {
    expect(physicalSidePadding('rtl', 24, 24 + 84)).toEqual({ paddingStart: 108, paddingEnd: 24 });
  });
});
