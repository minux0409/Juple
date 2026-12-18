'use client';

import { useParams } from 'next/navigation';
import { PageTitle } from '../../../v2/ui';
import { BackToUsers, UserLinksView } from '../../UserLinks';

function parseId(value: string | string[] | undefined): number | null {
  const text = Array.isArray(value) ? value[0] : value;
  return text && /^[1-9][0-9]{0,17}$/.test(text) ? Number(text) : null;
}

/** 사용자 > 저장 링크: the Owner's read-only list of what one member saved. */
export default function UserLinksPage() {
  const id = parseId(useParams<{ userId: string }>().userId);
  if (!id) {
    return <p className="v2-state">페이지를 찾을 수 없습니다.</p>;
  }

  return (
    <>
      <PageTitle eyebrow="사용자" title="저장 링크" />
      <BackToUsers userId={id} />
      <UserLinksView userId={id} />
    </>
  );
}
