'use client';

import Link from 'next/link';
import { useState } from 'react';
import { atJupleId, formatNumber, formatSeoulInstant } from '../../../lib/adminV2';
import { failureMessage } from '../../../lib/adminModel';
import {
  DEFAULT_LINKS_QUERY,
  LINK_PAGE_SIZES,
  MAX_LINK_SEARCH_LENGTH,
  collectionLabel,
  linkPageCount,
  linkStateLabel,
  linkTitle,
  updatedAtLabel,
  userLinkPath,
  userLinksPath,
  type LinkPageSize,
  type LinkSearchField,
  type LinkSort,
  type LinkStatusFilter,
  type UserLink,
  type UserLinksPage,
  type UserLinksQuery,
} from '../../../lib/userLinks';
import { useAdmin } from '../AdminRoot';
import { LoadState, Panel, Segmented } from '../v2/ui';
import { useAdminResource } from '../v2/useAdminResource';

/**
 * 저장 링크: one member's saved links for the Owner. Read only - nothing here edits, deletes or opens a link. Paging, search, sorting and
 * the state filter are done by the API, so a member's whole library is never loaded at once. Addresses are shown masked; the original is
 * fetched only by an explicit, separately audited click. No preview image is loaded from the web (only the member's own uploaded photo).
 */
export function UserLinksView({ userId, heading = true }: { readonly userId: number; readonly heading?: boolean }) {
  const { me } = useAdmin();
  const [input, setInput] = useState('');
  const [query, setQuery] = useState<UserLinksQuery>(DEFAULT_LINKS_QUERY);
  const [openId, setOpenId] = useState<number | null>(null);
  const list = useAdminResource<UserLinksPage>(me.role === 'Owner' ? userLinksPath(userId, query) : null, 15_000);

  if (me.role !== 'Owner') {
    return (
      <Panel title="저장 링크">
        <p className="v2-state">저장 링크는 Owner 관리자만 볼 수 있습니다.</p>
      </Panel>
    );
  }

  const data = list.data && list.data.userId === userId ? list.data : null;
  const pages = data ? linkPageCount(data.total, data.pageSize) : 1;
  const change = (patch: Partial<UserLinksQuery>) => setQuery(previous => ({ ...previous, ...patch, page: 'page' in patch ? (patch.page as number) : 1 }));
  const filtered = query.search.trim() !== '' || query.status !== 'all';

  return (
    <div className="v2-user-links">
      {openId !== null ? <LinkDetail key={openId} linkId={openId} onClose={() => setOpenId(null)} userId={userId} /> : null}
      <Panel
        title={
          heading && data ? (
            <span className="v2-user-heading">
              <span className="ltr">{atJupleId(data.jupleId)}</span>
              {data.displayName ? <span>{data.displayName}</span> : null}
            </span>
          ) : '저장 링크'
        }
      >
        <dl className="v2-facts v2-link-counts" aria-label="저장 링크 수">
          <div><dt>전체 링크</dt><dd>{data ? `${formatNumber(data.counts.total)}개` : '-'}</dd></div>
          <div><dt>정상 보관</dt><dd>{data ? `${formatNumber(data.counts.active)}개` : '-'}</dd></div>
          <div><dt>휴지통</dt><dd>{data ? `${formatNumber(data.counts.trash)}개` : '-'}</dd></div>
        </dl>
        <form
          className="v2-toolbar"
          onSubmit={event => {
            event.preventDefault();
            change({ search: input });
          }}
        >
          <select aria-label="검색 항목" onChange={event => setQuery(previous => ({ ...previous, searchField: event.target.value as LinkSearchField }))} value={query.searchField}>
            <option value="all">제목 + URL</option>
            <option value="title">제목</option>
            <option value="url">URL</option>
            <option value="site">사이트·도메인</option>
          </select>
          <input
            aria-label="검색어"
            autoComplete="off"
            maxLength={MAX_LINK_SEARCH_LENGTH}
            onChange={event => setInput(event.target.value)}
            placeholder={query.searchField === 'site' ? '예: youtube.com' : '검색어'}
            value={input}
          />
          <button className="primary" type="submit">검색</button>
          <Segmented<LinkStatusFilter>
            label="보관 상태"
            onChange={status => change({ status })}
            options={[{ value: 'all', label: '전체' }, { value: 'active', label: '정상 보관' }, { value: 'trash', label: '휴지통' }]}
            value={query.status}
          />
          <select aria-label="정렬" onChange={event => change({ sort: event.target.value as LinkSort })} value={query.sort}>
            <option value="savedDesc">최신 저장순</option>
            <option value="savedAsc">오래된 저장순</option>
          </select>
          <select aria-label="페이지당 개수" onChange={event => change({ pageSize: Number(event.target.value) as LinkPageSize })} value={query.pageSize}>
            {LINK_PAGE_SIZES.map(size => <option key={size} value={size}>{size}개씩</option>)}
          </select>
          {filtered ? (
            <button
              onClick={() => {
                setInput('');
                setQuery(previous => ({ ...DEFAULT_LINKS_QUERY, sort: previous.sort, pageSize: previous.pageSize }));
              }}
              type="button"
            >
              초기화
            </button>
          ) : null}
        </form>
        <div className="v2-table-scroll">
          <table className="v2-table v2-link-table">
            <thead>
              <tr>
                <th scope="col">썸네일</th>
                <th scope="col">저장된 제목</th>
                <th scope="col">원본 URL</th>
                <th scope="col">사이트</th>
                <th scope="col">저장 일시</th>
                <th scope="col">수정 일시</th>
                <th scope="col">소속 컬렉션</th>
                <th scope="col">상태</th>
              </tr>
            </thead>
            <tbody>
              {(data?.items ?? []).map(link => (
                <tr
                  aria-selected={link.id === openId}
                  className="v2-row-button"
                  key={link.id}
                  onClick={() => setOpenId(link.id === openId ? null : link.id)}
                  onKeyDown={event => {
                    if (event.key === 'Enter' || event.key === ' ') {
                      event.preventDefault();
                      setOpenId(link.id === openId ? null : link.id);
                    }
                  }}
                  tabIndex={0}
                >
                  <td><Thumbnail link={link} /></td>
                  <td className="v2-link-title">{linkTitle(link)}</td>
                  <td className="ltr break v2-link-url">{link.url}{link.urlMasked ? <span className="v2-badge" title="인증 정보 등 민감한 부분을 가렸습니다">일부 가림</span> : null}</td>
                  <td className="ltr break">{link.domain || '-'}</td>
                  <td>{formatSeoulInstant(link.savedAtUtc)}</td>
                  <td className="v2-muted" title="Juple은 링크 수정 시각을 기록하지 않습니다">{updatedAtLabel(link, formatSeoulInstant)}</td>
                  <td><Collections link={link} /></td>
                  <td><span className={`v2-badge${link.inTrash ? ' v2-badge-trash' : ''}`}>{linkStateLabel(link)}</span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <LoadState
          empty={data?.items.length === 0}
          emptyText={filtered ? '조건에 맞는 링크가 없습니다.' : '저장한 링크가 없습니다.'}
          error={list.error}
          loading={list.loading && !data}
          onRetry={list.reload}
        />
        {data ? (
          <nav aria-label="페이지" className="v2-pager">
            <span className="v2-muted">
              {filtered ? `검색 결과 ${formatNumber(data.total)}개` : `전체 ${formatNumber(data.total)}개`} · {query.page} / {pages} 페이지
            </span>
            <button disabled={query.page <= 1} onClick={() => setQuery(previous => ({ ...previous, page: previous.page - 1 }))} type="button">이전</button>
            <button disabled={query.page >= pages} onClick={() => setQuery(previous => ({ ...previous, page: previous.page + 1 }))} type="button">다음</button>
          </nav>
        ) : null}
      </Panel>
    </div>
  );
}

function Thumbnail({ link }: { readonly link: UserLink }) {
  const [failed, setFailed] = useState(false);
  if (link.thumbnailUrl && !failed) {
    // eslint-disable-next-line @next/next/no-img-element -- a short-lived signed URL of the member's own photo; no optimizer proxy.
    return <img alt="" className="v2-link-thumb" height={48} loading="lazy" onError={() => setFailed(true)} referrerPolicy="no-referrer" src={link.thumbnailUrl} width={48} />;
  }
  return (
    <span className="v2-link-thumb v2-link-thumb-empty" title={link.hasExternalPreview ? '웹 미리보기 주소가 저장되어 있지만 Admin은 외부 이미지를 불러오지 않습니다' : '이미지 없음'}>
      {link.hasExternalPreview ? '웹' : '-'}
    </span>
  );
}

function Collections({ link }: { readonly link: UserLink }) {
  if (link.collections.length === 0) {
    return <span className="v2-muted">없음</span>;
  }
  return (
    <span className="v2-link-collections">
      {link.collections.map((collection, index) => (
        <span className={`v2-badge${collection.ownedByMember ? '' : ' v2-badge-foreign'}`} key={`${collection.collectionId ?? 'x'}-${index}`}>{collectionLabel(collection)}</span>
      ))}
    </span>
  );
}

/** One link with the member's memo. The address is masked until the Owner asks for the original; that ask is recorded by the API. */
function LinkDetail({ userId, linkId, onClose }: { readonly userId: number; readonly linkId: number; readonly onClose: () => void }) {
  const { api, reportFailure } = useAdmin();
  const detail = useAdminResource<UserLink>(userLinkPath(userId, linkId), 15_000);
  const [revealed, setRevealed] = useState<string | null>(null);
  const [revealError, setRevealError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const link = detail.data;

  const reveal = async () => {
    setBusy(true);
    setRevealError(null);
    try {
      const original = await api<UserLink>({ path: userLinkPath(userId, linkId, true) });
      setRevealed(original.url);
    } catch (error) {
      reportFailure(error);
      setRevealError(failureMessage(error));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Panel actions={<button onClick={onClose} type="button">닫기</button>} className="v2-link-detail" title="링크 상세">
      {link ? (
        <>
          <dl className="v2-facts">
            <div><dt>저장된 제목</dt><dd>{linkTitle(link)}</dd></div>
            <div><dt>사이트</dt><dd className="ltr">{link.domain || '-'}</dd></div>
            <div><dt>저장 일시</dt><dd>{formatSeoulInstant(link.savedAtUtc)}</dd></div>
            <div><dt>수정 일시</dt><dd>{updatedAtLabel(link, formatSeoulInstant)}</dd></div>
            <div><dt>상태</dt><dd>{linkStateLabel(link)}{link.inTrash ? ` (${formatSeoulInstant(link.trashedAtUtc)}에 이동)` : ''}</dd></div>
          </dl>
          <p className="v2-detail-label">원본 URL</p>
          <p className="ltr break v2-link-address">{revealed ?? link.url}</p>
          {link.urlMasked && revealed === null ? (
            <p>
              <button disabled={busy} onClick={() => void reveal()} type="button">원본 주소 보기</button>{' '}
              <span className="v2-muted">민감한 부분을 가렸습니다. 원본을 보면 조회 기록이 남습니다.</span>
            </p>
          ) : null}
          {revealError ? <p className="v2-field-error" role="alert">{revealError}</p> : null}
          <p className="v2-detail-label">메모</p>
          <p className="v2-link-memo">{link.memo?.trim() ? link.memo : <span className="v2-muted">메모 없음</span>}</p>
          <p className="v2-detail-label">소속 컬렉션</p>
          <Collections link={link} />
          <p className="v2-footnote">조회 전용입니다. 링크를 수정하거나 삭제할 수 없고, 주소로 접속하거나 정보를 다시 수집하지 않습니다. 이 조회는 감사 기록에 남습니다.</p>
        </>
      ) : null}
      <LoadState error={detail.error} loading={detail.loading && !link} onRetry={detail.reload} />
    </Panel>
  );
}

/** The 저장 링크 route's link back to the member list. */
export function BackToUsers({ userId }: { readonly userId: number }) {
  return (
    <p className="v2-users-links">
      <Link href="/users">← 사용자 목록</Link> · <Link href={`/users/${userId}`}>사용자 상세</Link>
    </p>
  );
}
