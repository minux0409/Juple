import { Text, View } from 'react-native';
import { UserAvatar } from '../components/UserAvatar';
import { colors, themedStyles } from '../theme/tokens';
import type { Collection } from './api/collectionsApi';
import { isCollaborative } from './collectionAccess';
import { COLLECTION_LARGE_PEOPLE } from './collectionLargeCard';
import { OwnerCrown } from './OwnerCrown';
import { participantsWithSelf, type SelfParticipant } from './participantsWithSelf';

const { avatarSize: AVATAR_SIZE, circleSize: CIRCLE_SIZE, overlap: OVERLAP, rowHeight: ROW_HEIGHT, crownGlyph: CROWN_GLYPH, moreFontSize: MORE_FONT_SIZE } = COLLECTION_LARGE_PEOPLE;

type StripCollection = Pick<Collection, 'id' | 'accessRole' | 'hasCollaborators' | 'isPublicShareActive' | 'participantPreview' | 'otherParticipantCount'>;

/**
 * The large Collection card's people row: for a shared Collection the people the list row already reports - no shared mark (the list
 * and the small grid keep theirs), the first face starts at the name's start edge -
 * (participantPreview: up to two OTHER participants - never pending invitees or join requests - with their photos, signed by the server)
 * plus the signed-in person (`self`, from the screen's one profile read; first when they own it, else last - the Web's rule), overlapping
 * like ParticipantAvatarStack but smaller (COLLECTION_LARGE_PEOPLE), then "+N" for everyone else. Nothing is requested per card. A personal
 * Collection draws nothing, but the row keeps its height so the cards of one line stay equally tall. Decorative: the card's own
 * accessibility label speaks for it. Starts at the card's start edge (mirrored under RTL - the overlap is a logical margin).
 */
export function CollectionParticipantStrip({ collection, self = null }: { readonly collection: StripCollection; readonly self?: SelfParticipant | null }) {
  const shared = isCollaborative(collection);
  const preview = shared ? collection.participantPreview ?? [] : [];
  const { people, selfAdded } = shared ? participantsWithSelf(preview, collection.accessRole, self) : { people: preview, selfAdded: false };
  // otherParticipantCount counts the OTHER people; the signed-in person, when drawn, is one more.
  const total = (collection.otherParticipantCount ?? preview.length) + (selfAdded ? 1 : 0);
  const hidden = shared ? Math.max(0, total - people.length) : 0;
  const layers = people.length + (hidden > 0 ? 1 : 0);
  return (
    <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={styles.strip} testID={`collection-large-people-${collection.id}`}>
      {people.map((person, index) => (
        <View
          key={person.jupleId}
          style={[styles.ring, index > 0 && styles.overlap, { zIndex: layers - index }]}
          testID={`collection-large-person-${person.jupleId}`}
        >
          <UserAvatar displayName={person.displayName} imageUrl={person.profileImageUrl} imageVersion={person.profileImageVersion} jupleId={person.jupleId} size={AVATAR_SIZE} />
          {person.role === 'owner' ? <OwnerCrown avatarSize={AVATAR_SIZE} glyphSize={CROWN_GLYPH} testID="collection-large-owner-crown" /> : null}
        </View>
      ))}
      {hidden > 0 ? (
        <View style={[styles.ring, people.length > 0 && styles.overlap]}>
          <View style={styles.more}>
            <Text allowFontScaling={false} numberOfLines={1} style={styles.moreLabel} testID="collection-large-more">+{hidden}</Text>
          </View>
        </View>
      ) : null}
    </View>
  );
}

const styles = themedStyles(() => ({
  // Always one row tall, with or without people, so a line of cards keeps one height. The first circle's ring (the card's colour) is
  // pulled outside the start edge, so the first visible icon or photo starts exactly where the picture and the name start.
  strip: { alignItems: 'center', alignSelf: 'stretch', flexDirection: 'row', height: ROW_HEIGHT, marginStart: -(CIRCLE_SIZE - AVATAR_SIZE) / 2 },
  ring: {
    alignItems: 'center',
    // The card's own surface (the large card is a link-card frame), so the overlap ring reads as a gap between faces.
    backgroundColor: colors.surface,
    borderRadius: CIRCLE_SIZE / 2,
    height: CIRCLE_SIZE,
    justifyContent: 'center',
    width: CIRCLE_SIZE,
  },
  overlap: { marginStart: -OVERLAP },
  more: {
    alignItems: 'center',
    backgroundColor: colors.brandSoft,
    borderRadius: AVATAR_SIZE / 2,
    height: AVATAR_SIZE,
    justifyContent: 'center',
    width: AVATAR_SIZE,
  },
  moreLabel: { color: colors.brandText, fontSize: MORE_FONT_SIZE, fontWeight: '700' },
}));
