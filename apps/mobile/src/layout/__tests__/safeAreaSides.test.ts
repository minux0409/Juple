import { centeredSurfaceSideInsets } from '../safeAreaSides';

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
