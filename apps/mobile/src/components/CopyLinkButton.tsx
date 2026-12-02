import { useTranslation } from 'react-i18next';
import { Pressable } from './Pressable';
import { useAppToast } from './AppToast';
import { CopyIcon } from '../icons/CopyIcon';
import { copySavedLinkUrl, systemAnnouncesCopy } from '../items/copyLink';
import { colors, themedStyles } from '../theme/tokens';

interface CopyLinkButtonProps {
  /** The saved link's ORIGINAL url, copied whole. */
  readonly url: string;
  /** The same two sizes as OpenOriginalLinkButton, which this always sits directly before. */
  readonly variant: 'row' | 'card';
  /** Icon colour; defaults to the 바로가기 button's (textSecondary). */
  readonly color?: string;
  readonly iconSize?: number;
  readonly testID?: string;
}

/**
 * 링크 복사: the icon button just before 바로가기 in List rows, Grid cards and Item Details - same icon size, colour and touch target.
 * A control of its own: its press never reaches the card's tap (Item Details) nor opens the page. The confirmation is the multi-select
 * copy's (items/copyLink): the app's toast, except where the system already confirms every clipboard write (Android 13+).
 */
export function CopyLinkButton({ url, variant, color = colors.textSecondary, iconSize, testID = 'saved-link-copy' }: CopyLinkButtonProps) {
  const { t } = useTranslation();
  const { showNotificationToast } = useAppToast();
  const isRow = variant === 'row';
  return (
    <Pressable
      accessibilityLabel={t('item.copyLink')}
      accessibilityRole="button"
      hitSlop={isRow ? 4 : 6}
      onPress={event => {
        event?.stopPropagation();
        if (!copySavedLinkUrl(url)) {
          showNotificationToast(t('item.linkCopyFailed'));
        } else if (!systemAnnouncesCopy()) {
          showNotificationToast(t('item.linkCopied'));
        }
      }}
      style={({ pressed }) => [isRow ? styles.row : styles.card, pressed && styles.pressed]}
      testID={testID}
    >
      <CopyIcon color={color} size={iconSize ?? (isRow ? 20 : 16)} />
    </Pressable>
  );
}

const styles = themedStyles(() => ({
  // The same targets as OpenOriginalLinkButton: 44dp in a row; 28dp (+ hitSlop) in a card's meta line.
  row: { alignItems: 'center', height: 44, justifyContent: 'center', width: 44 },
  card: { alignItems: 'center', height: 28, justifyContent: 'center', width: 28, marginEnd: 4 },
  pressed: { opacity: 0.55 },
}));
