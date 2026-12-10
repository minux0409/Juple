import { parseSocialPushEvent } from '../../push/pushEvents';
import { legacyPushTarget, navigationActionFor, parseNotificationTarget } from '../notificationTarget';

describe('an answered support inquiry as a notification target', () => {
  it('the server target opens that inquiry; a malformed id is unavailable', () => {
    expect(parseNotificationTarget({ kind: 'supportInquiry', inquiryId: 7 })).toEqual({ kind: 'supportInquiry', inquiryId: 7 });
    expect(parseNotificationTarget({ kind: 'supportInquiry', inquiryId: 0 })).toEqual({ kind: 'unavailable' });
    expect(parseNotificationTarget({ kind: 'supportInquiry' })).toEqual({ kind: 'unavailable' });
  });

  it('the push carries only the inquiry id, and opens it even without the notification lookup', () => {
    expect(parseSocialPushEvent({ type: 'supportInquiryAnswered', inquiryId: '12', answer: 'never read from a push' })).toEqual({
      type: 'supportInquiryAnswered',
      collectionId: null,
      publicId: null,
      inquiryId: 12,
    });
    expect(legacyPushTarget({ type: 'supportInquiryAnswered', inquiryId: '12' })).toEqual({ kind: 'supportInquiry', inquiryId: 12 });
    expect(legacyPushTarget({ type: 'supportInquiryAnswered' })).toBeNull();
  });

  it('navigates to the inquiry detail, re-reading one that is already open', () => {
    expect(navigationActionFor({ kind: 'supportInquiry', inquiryId: 7 }, 99)).toEqual({ name: 'SupportInquiryDetail', params: { inquiryId: 7, refreshToken: 99 } });
  });
});
