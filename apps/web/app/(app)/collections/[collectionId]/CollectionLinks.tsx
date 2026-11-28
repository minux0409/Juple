'use client';
import { useEffect, useRef, useState } from 'react';
import { useSignedInApp } from '../../AppRoot';
import { isSessionLost } from '../../../../lib/authSession';
import { unlockHeaders } from '../../../../lib/collectionUnlock';
import { collectionLinkView, inCollectionContext, type CollectionItemsPage, type LinkView, type LinkViewMode } from '../../../../lib/savedLinks';
import { appendPage, canLoadMore, failLoadingMore, firstPage, startLoadingMore, type PagedState } from '../../../../lib/paging';
import { affectsList, removesFromList } from '../../../../lib/itemChanges';
import { useItemsChanged } from '../../useItemsChanged';
import { SavedLinkList } from '../../SavedLinkList';
import { SavedLinkSkeleton } from '../../Skeletons';
import { LoadFailed } from '../../PageStates';
import { LoadMore } from '../../InfiniteScroll';
import styles from '../../app.module.css';
type State = {kind:'loading'} | {kind:'failed'} | ({kind:'loaded'} & PagedState<LinkView>);
/** One keyset-paged newest-first list; no date grouping, all view modes share the same loaded rows. */
export function CollectionLinks({collectionId, showAdders, viewMode, onBlocked, onOpened}: {
 readonly collectionId:number; readonly showAdders:boolean; readonly viewMode:LinkViewMode;
 readonly onBlocked:(error:unknown)=>boolean; readonly onOpened:()=>void;
}) {
 const {api, dictionary, onSessionLost}=useSignedInApp();
 const [state,setState]=useState<State>({kind:'loading'});
 const [reload,setReload]=useState(0);
 const epoch=useRef(0);
 const paging=useRef(false);
 const read = async(cursor:string|null) => {
   const query=new URLSearchParams({limit:'50',sort:'dateDesc'}); if(cursor) query.set('cursor',cursor);
   const page=await api<CollectionItemsPage>({path:`/api/v1/collections/${collectionId}/items?${query}`,headers:unlockHeaders(collectionId)});
   return {items:page.items.map(entry=>inCollectionContext(collectionLinkView(entry,collectionId,{showAdder:showAdders}),collectionId)),nextCursor:page.nextCursor};
 };
 useEffect(()=>{
   let active=true; const run=++epoch.current; paging.current=false;
   read(null).then(page=>{if(active && run===epoch.current){setState({kind:'loaded',...firstPage(page.items,page.nextCursor)});onOpened();}},error=>{
    if(!active)return; if(isSessionLost(error))onSessionLost();else if(!onBlocked(error))setState({kind:'failed'});
   });
   return()=>{active=false;epoch.current=run+1;};
   // The list lifetime is its collection and reload token, never the view mode or inline callbacks.
   // eslint-disable-next-line react-hooks/exhaustive-deps
 },[api,collectionId,showAdders,reload]);
 useItemsChanged(change=>{
   const scope={kind:'collection' as const,collectionId}; if(!affectsList(change,scope))return;
   if(removesFromList(change,scope))setState(current=>current.kind==='loaded'?{...current,items:current.items.filter(item=>item.id!==change.itemId)}:current);
   else setReload(value=>value+1);
 });
 const more=async()=>{
  if(state.kind!=='loaded'||!canLoadMore(state)||paging.current)return;
  paging.current=true;const run=epoch.current;
  const cursor=state.nextCursor;setState({kind:'loaded',...startLoadingMore(state)});
  try{const page=await read(cursor);if(run!==epoch.current)return;setState(current=>current.kind==='loaded'?{kind:'loaded',...appendPage(current,page,item=>item.id)}:current);}
  catch(error){if(run!==epoch.current)return;if(isSessionLost(error))onSessionLost();else if(!onBlocked(error))setState(current=>current.kind==='loaded'?{kind:'loaded',...failLoadingMore(current)}:current);}
  finally{if(run===epoch.current)paging.current=false;}
 };
 if(state.kind==='loading')return <SavedLinkSkeleton count={6} mode={viewMode}/>;
 if(state.kind==='failed')return <LoadFailed dictionary={dictionary} onRetry={()=>setReload(value=>value+1)}/>;
 if(!state.items.length)return <p className={styles.emptyState}>{dictionary.collectionItemsEmpty}</p>;
 return <div data-continuous-collection-links><SavedLinkList dictionary={dictionary} links={state.items} mode={viewMode}/><LoadMore dictionary={dictionary} state={state} skeleton={<SavedLinkSkeleton count={4} mode={viewMode}/>} onLoadMore={()=>void more()}/></div>;
}
