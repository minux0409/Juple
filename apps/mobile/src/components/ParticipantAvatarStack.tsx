import type { ReactNode } from 'react';
import { StyleSheet, Text, View, type Insets, type StyleProp, type ViewStyle } from 'react-native';
import { Pressable } from './Pressable';
import { PressedShape } from './PressedShape';
import { OwnerCrown } from '../collections/OwnerCrown';
import { colors, minTouchTarget, spacing, themedStyles } from '../theme/tokens';
import { UserAvatar } from './UserAvatar';

/** The part of a participant the stack needs - what the participant list already returns. */
export interface StackedParticipant {
  readonly jupleId: string;
  readonly displayName: string | null;
  readonly profileImageUrl?: string | null;
  readonly profileImageVersion?: string | null;
  /** The server's role name; "owner" marks the circle with the crown. */
  readonly role?: string;
}

interface ParticipantAvatarStackProps {
  /** null while they are still loading: small placeholder circles take their place (same size, same row). */
  readonly participants: readonly StackedParticipant[] | null;
  /** How many placeholder circles to draw while participants is null. */
  readonly placeholderCount?: number;
  /** How many circles are drawn before the rest collapse into one "+N" circle. */
  readonly maxVisible?: number;
  /**
   * Up to this many photos, then one "+N" circle for everyone else (6 people with 5 = five photos and "+1"). When set it replaces
   * maxVisible's rule (which counts the "+N" circle as one of its places).
   */
  readonly maxAvatars?: number;
  /** Placement only (e.g. inside a row of header actions). */
  readonly style?: StyleProp<ViewStyle>;
  /** For a row that gives the stack less height than minTouchTarget: the touch area grows beyond it instead. */
  readonly hitSlop?: Insets;
  readonly onPress: () => void;
  readonly accessibilityLabel: string;
  readonly accessibilityHint?: string;
  readonly testID?: string;
  readonly trailing?: ReactNode;
}

const AVATAR_SIZE = 28;
const RING_WIDTH = 2;
const OVERLAP = 10;
const CIRCLE_SIZE = AVATAR_SIZE + RING_WIDTH * 2;

/** The stack's circle geometry, for other rows of overlapping people that must look the same (e.g. the large Collection cards). */
export const PARTICIPANT_STACK_GEOMETRY = { avatarSize: AVATAR_SIZE, circleSize: CIRCLE_SIZE, overlap: OVERLAP } as const;

/**
 * A compact, tappable row of small overlapping circular profile photos (a person without one shows
 * their initial - see UserAvatar), the first `maxVisible` people and a "+N" circle for everyone else.
 * The whole row is one button; the row's start edge is the first person, mirrored under RTL because
 * the overlap is a logical margin.
 */
export function ParticipantAvatarStack({
  participants,
  placeholderCount = 2,
  maxVisible = 4,
  maxAvatars,
  style,
  hitSlop,
  onPress,
  accessibilityLabel,
  accessibilityHint,
  testID,
  trailing,
}: ParticipantAvatarStackProps) {
  // A single overflow circle takes the place of the last slot, never an extra one - so "+N" always
  // stands for at least two people (never one person hidden behind a number).
  const loaded = participants ?? [];
  const visible = maxAvatars !== undefined ? loaded.slice(0, maxAvatars) : loaded.length > maxVisible ? loaded.slice(0, maxVisible - 1) : loaded;
  const hasOverflow = visible.length < loaded.length;
  const placeholderLimit = maxAvatars ?? maxVisible;
  const hiddenCount = loaded.length - visible.length;

  return (
    <Pressable
      accessibilityHint={accessibilityHint}
      accessibilityLabel={accessibilityLabel}
      accessibilityRole="button"
      disabled={participants === null}
      hitSlop={hitSlop}
      pressFeedback={false}
      onPress={onPress}
      style={[styles.row, style]}
      testID={testID}
    >
      {({ pressed }) => <>
      <View style={styles.capsule}>
      {participants === null
        ? Array.from({ length: Math.max(1, Math.min(placeholderCount, placeholderLimit)) }, (_, index) => (
            <View key={index} style={[styles.ring, index > 0 && styles.overlap]} testID={`${testID ?? 'participant-stack'}-placeholder-${index}`}>
              <View style={styles.placeholder} />
            </View>
          ))
        : null}
      {visible.map((participant, index) => (
        // Earlier circles paint above later ones (zIndex), so the Owner's crown on the first circle's end corner is never covered by the overlap.
        <View key={participant.jupleId} style={[styles.ring, index > 0 && styles.overlap, { zIndex: visible.length - index }]} testID={`${testID ?? 'participant-stack'}-avatar-${participant.jupleId}`}>
          <UserAvatar
            displayName={participant.displayName}
            imageUrl={participant.profileImageUrl}
            imageVersion={participant.profileImageVersion}
            jupleId={participant.jupleId}
            size={AVATAR_SIZE}
          />
          {participant.role === 'owner' ? <OwnerCrown avatarSize={AVATAR_SIZE} testID={`${testID ?? 'participant-stack'}-owner-crown`} /> : null}
        </View>
      ))}
      {hasOverflow ? (
        <View style={[styles.ring, styles.overlap]}>
          <View style={styles.more}>
            <Text allowFontScaling={false} numberOfLines={1} style={styles.moreLabel} testID={`${testID ?? 'participant-stack'}-more`}>
              +{hiddenCount}
            </Text>
          </View>
        </View>
      ) : null}
      <View pointerEvents="none" style={[StyleSheet.absoluteFill, { zIndex: visible.length + 1 }]}>
        <PressedShape borderRadius={CIRCLE_SIZE / 2} pressed={pressed} strong />
      </View>
      </View>
      {trailing}
      </>}
    </Pressable>
  );
}

const styles = themedStyles(() => ({
  capsule: { alignItems: 'center', borderRadius: CIRCLE_SIZE / 2, flexDirection: 'row' },
  // The row is a full touch target tall, though the circles are small.
  row: {
    alignItems: 'center',
    alignSelf: 'flex-start',
    flexDirection: 'row',
    marginTop: spacing.xs,
    minHeight: minTouchTarget,
  },
  ring: {
    alignItems: 'center',
    backgroundColor: colors.background,
    borderRadius: CIRCLE_SIZE / 2,
    height: CIRCLE_SIZE,
    justifyContent: 'center',
    width: CIRCLE_SIZE,
  },
  overlap: { marginStart: -OVERLAP },
  placeholder: { backgroundColor: colors.brandSoft, borderRadius: AVATAR_SIZE / 2, height: AVATAR_SIZE, width: AVATAR_SIZE },
  more: {
    alignItems: 'center',
    backgroundColor: colors.brandSoft,
    borderRadius: AVATAR_SIZE / 2,
    height: AVATAR_SIZE,
    justifyContent: 'center',
    width: AVATAR_SIZE,
  },
  moreLabel: { color: colors.brandText, fontSize: 11, fontWeight: '700' },
}));
