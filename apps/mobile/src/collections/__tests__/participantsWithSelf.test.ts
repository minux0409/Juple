import { participantsWithSelf } from '../participantsWithSelf';

const me = { jupleId: 'ME000001', displayName: '나', profileImageUrl: 'https://img/me', profileImageVersion: 'v1' };
const owner = { jupleId: 'OW000001', displayName: 'Owner', role: 'owner' };
const member = { jupleId: 'MB000001', displayName: null, role: 'contributor' };

describe('participantsWithSelf (the Web rule, apps/web/lib/collectionSharing.ts)', () => {
  it('an Owner leads the row; a member comes after the others', () => {
    expect(participantsWithSelf([member], 'owner', me).people.map(person => [person.jupleId, person.role])).toEqual([['ME000001', 'owner'], ['MB000001', 'contributor']]);
    expect(participantsWithSelf([owner, member], 'contributor', me).people.map(person => [person.jupleId, person.role])).toEqual([
      ['OW000001', 'owner'], ['MB000001', 'contributor'], ['ME000001', 'contributor'],
    ]);
    expect(participantsWithSelf([owner], 'viewer', me).people.at(-1)).toMatchObject({ isMe: true, role: 'viewer', profileImageUrl: 'https://img/me', profileImageVersion: 'v1' });
  });

  it('never draws the signed-in person twice, and invents nobody without a profile', () => {
    const already = participantsWithSelf([{ ...owner, jupleId: 'ME000001' }, member], 'owner', me);
    expect(already.people).toHaveLength(2);
    expect(already.selfAdded).toBe(false);
    expect(participantsWithSelf([owner], 'contributor', null)).toEqual({ people: [owner], selfAdded: false });
    expect(participantsWithSelf([owner], 'contributor', me).selfAdded).toBe(true);
  });
});
