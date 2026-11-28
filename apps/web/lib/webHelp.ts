import type { AppDictionary } from './appI18n.ts';
export const WEB_HELP_SECTIONS = [{"id": "save", "topics": ["pasteShare", "review"]}, {"id": "homeArchive", "topics": ["home", "archive", "linkDetails"]}, {"id": "viewing", "topics": ["searchSort", "viewModes"]}, {"id": "selection", "topics": ["selectLinks", "selectCollections"]}, {"id": "collections", "topics": ["createCollection", "favorites", "manageLinks"]}, {"id": "sharing", "topics": ["publicLink", "invite", "roles", "joinRequests", "approvals", "comments"]}, {"id": "protection", "topics": ["collectionLock", "accessPassword"]}, {"id": "friends", "topics": ["friends", "blockReport"]}, {"id": "notifications", "topics": ["notificationCenter", "notices"]}, {"id": "trash", "topics": ["deleteRestore"]}, {"id": "membership", "topics": ["trialPeriod", "plansBilling", "restorePurchases", "cancelSubscription", "afterTrial"]}, {"id": "account", "topics": ["profilePhoto", "settings", "legalDocs", "deleteAccount", "useOnWeb"]}] as const;
export type WebHelpTopic = (typeof WEB_HELP_SECTIONS)[number]['topics'][number];
export function webHelpBody(topic:WebHelpTopic,d:AppDictionary):string {
 const body=d[`helpTopic_${topic}_Body`];
 const select = d.webHelpSelectionBody;
 switch(topic) {
  case 'pasteShare': return body.split('\n\n')[0];
  case 'home': return body.split('\n\n')[0];
  case 'linkDetails': return body.split('\n\n')[0]+'\n\n'+d.sharedItemReadOnly;
  case 'searchSort': return `${d.archiveSearchPlaceholder} · ${d.navCollections}\n\n${d.archiveSearchMinHint}`;
  case 'viewModes': return `${d.viewList} · ${d.viewGrid} · ${d.viewImage}`;
  case 'selectLinks': return `${select}\n\n${d.selectionChangeCollection} · ${d.selectionCopyLinks} · ${d.selectionShareLinks} · ${d.delete}\n\n${d.selectionCopyToCollection} · ${d.removeFromCollection}`;
  case 'selectCollections': return `${select}\n\n${d.selectionLock} · ${d.lockRemoveAction} · ${d.selectionDeleteAndLeaveConfirm}\n\n${d.collectionLockedWebMessage}`;
  case 'manageLinks': return `${select}\n\n${d.selectionCopyToCollection} · ${d.selectionMoveToCollection} · ${d.removeFromCollection}`;
  case 'joinRequests': return body.split('\n\n')[0]+'\n\n'+d.shareEntryPendingMessage;
  case 'collectionLock': return `${d.lockPasswordNotConfigured}\n\n${select}\n${d.selectionLock} · ${d.lockRemoveAction}\n\n${d.collectionLockedWebMessage}`;
  case 'friends': return `${d.tourGuide_friends_Summary}\n\n${d.friendsLookupHint}\n\n${d.friendsSearch} · ${d.friendsNote} · ${d.friendsRemove}`;
  case 'deleteRestore': return `${d.inboxDeleteConfirmMessage}\n\n${d.removeFromCollection}`;
  case 'restorePurchases': return d.membershipGetInApp+'\n\n'+body;
  case 'settings': return d.tourGuide_settings_Summary;
  case 'useOnWeb': return d.tourGuide_mainOnboarding_Summary;
  default: return body;
 }
}
