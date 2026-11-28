/** Admin fetches the approved document from the same API as Mobile/Web; no copied legal text or local approval list. */
export const TERMS_STATUS_PATH = '/api/v1/users/me/terms';
export const TERMS_ACCEPT_PATH = '/api/v1/users/me/terms-acceptance';
export interface ConsentStatus {
  readonly currentVersion: string;
  readonly acceptedVersion: string | null;
  readonly isAccepted: boolean;
}
export function parseConsentStatus(raw: unknown): ConsentStatus | null {
  if (!raw || typeof raw !== 'object') return null;
  const value = raw as ConsentStatus;
  if (typeof value.currentVersion !== 'string' || !value.currentVersion || typeof value.isAccepted !== 'boolean') return null;
  if (value.isAccepted && value.acceptedVersion !== value.currentVersion) return null;
  return { currentVersion: value.currentVersion, acceptedVersion: typeof value.acceptedVersion === 'string' ? value.acceptedVersion : null, isAccepted: value.isAccepted };
}
export type ConsentBlock = {readonly kind:'p';readonly text:string} | {readonly kind:'ul'|'ol';readonly items:readonly string[]};
export interface ConsentDocument {
  readonly version:string;
  readonly contentHash:string;
  readonly language:'ko';
  readonly requestedLanguage:'ko';
  readonly canAccept:true;
  readonly document:{readonly updated:string;readonly title:string;readonly intro:string;readonly sections:readonly {readonly id:string;readonly title:string;readonly blocks:readonly ConsentBlock[]}[]};
}
export function parseConsentDocument(raw:unknown, version:string):ConsentDocument|null {
  if (!raw || typeof raw !== 'object') return null;
  const value=raw as ConsentDocument;
  if(value.version!==version || value.language!=='ko' || value.requestedLanguage!=='ko' || value.canAccept!==true || !/^[a-f0-9]{64}$/.test(value.contentHash ?? ''))return null;
  const doc=value.document;
  if(!doc || doc.updated!==version || typeof doc.title!=='string' || typeof doc.intro!=='string' || !Array.isArray(doc.sections) || !doc.sections.length)return null;
  for(const section of doc.sections){
    if(!section || typeof section.id!=='string' || typeof section.title!=='string' || !Array.isArray(section.blocks))return null;
    for(const block of section.blocks){
      if(!block || (block.kind==='p' ? typeof block.text!=='string' : !['ul','ol'].includes(block.kind) || !Array.isArray(block.items) || block.items.some((item:unknown)=>typeof item!=='string')))return null;
    }
  }
  return value;
}
export async function verifyConsentHash(value:ConsentDocument):Promise<boolean> {
  const doc=value.document;
  const canonical=[doc.title,doc.intro,...doc.sections.flatMap(section=>[section.title,...section.blocks.flatMap(block=>block.kind==='p'?[block.text]:block.items)])].join('\n');
  const bytes=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(canonical));
  return [...new Uint8Array(bytes)].map(byte=>byte.toString(16).padStart(2,'0')).join('')===value.contentHash;
}
