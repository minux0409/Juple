import type { UserProfile } from '../api/profileApi';
import type { CollectionParticipant } from './api/collectionsApi';

/** The signed-in person as the Collections list draws them (the existing profile read - never a per-Collection request). */
export type SelfParticipant = Pick<UserProfile, 'jupleId' | 'displayName' | 'profileImageUrl' | 'profileImageVersion'>;

/**
 * The same rule as the Web (apps/web/lib/collectionSharing.ts participantsWithSelf): a list row's participantPreview names the OTHER
 * participants (Owner first, never the caller), so the signed-in person is added - first when they own the Collection (the Owner leads),
 * otherwise last. A preview that already holds them (matched by Juple ID) or an unknown profile is returned unchanged; no face is
 * invented. `selfAdded` says whether one more person than the server's otherParticipantCount is now on the row.
 */
export function participantsWithSelf(
  preview: readonly CollectionParticipant[],
  accessRole: string | undefined,
  self: SelfParticipant | null | undefined,
): { readonly people: readonly CollectionParticipant[]; readonly selfAdded: boolean } {
  if (!self || preview.some(person => person.isMe || person.jupleId === self.jupleId)) {
    return { people: preview, selfAdded: false };
  }
  const role = accessRole ?? 'contributor';
  const me: CollectionParticipant = {
    jupleId: self.jupleId,
    displayName: self.displayName,
    role,
    isMe: true,
    profileImageUrl: self.profileImageUrl ?? null,
    profileImageVersion: self.profileImageVersion ?? null,
  };
  return { people: role === 'owner' ? [me, ...preview] : [...preview, me], selfAdded: true };
}
