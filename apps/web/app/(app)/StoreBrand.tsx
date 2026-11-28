import { PlayMark, AppleMark } from './SidebarAppCard';
export function StoreBrand({ store }: { readonly store: 'google' | 'apple' }) { return store === 'google' ? <PlayMark /> : <AppleMark />; }
