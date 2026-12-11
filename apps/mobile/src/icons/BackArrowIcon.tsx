import Svg, { Path } from 'react-native-svg';
import { useLayoutDirection } from '../i18n/layoutDirection';

interface BackArrowIconProps {
  readonly size?: number;
  readonly color?: string;
}

/**
 * The navigation "back" arrow - the same Material arrow the Android header shows - drawn here so an iOS header can show
 * exactly that glyph instead of the system chevron. Mirrored in a right-to-left layout, as Android's is - the app's layout, which
 * follows the language chosen in Juple at once, never the native I18nManager flag (it is fixed per launch and also follows the
 * device: an English Juple on an Arabic device, or the first screen after Arabic -> English, pointed the wrong way).
 */
export function BackArrowIcon({ size = 24, color = '#111111' }: BackArrowIconProps) {
  const isRtl = useLayoutDirection() === 'rtl';
  return (
    <Svg height={size} style={isRtl ? mirrored : undefined} viewBox="0 0 24 24" width={size}>
      <Path d="M20 11H7.83l5.59-5.59L12 4l-8 8 8 8 1.41-1.41L7.83 13H20v-2z" fill={color} />
    </Svg>
  );
}

const mirrored = { transform: [{ scaleX: -1 }] };
