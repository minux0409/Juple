# 1.0.10 법적 문서 게시 패키지 (미게시)

**게시·승인·배포하지 않았습니다. 번역과 검토는 AI 작업이며 전문 법률 검수가 아닙니다.**

| 파일 | 내용 |
|---|---|
| `terms_build.py --version YYYY-MM-DD` | 개정 약관(ko)과 16개 언어 번역을 담은 `PublishedTerms.candidate.json` 생성. 번역은 모두 `pending` |
| `docs_ko_build.py` → `privacy.ko.md`, `account-deletion.ko.md` | 구현에 맞춘 개인정보처리방침·계정 삭제 안내 초안 |
| `translations/build.py` → `translations/out/` | 처리방침·계정 삭제 안내의 16개 언어 번역 후보 32개(`pending`, `status.json`) |
| `decisions.md` | 게시·배포 전에 확정할 법률 검토·운영자 결정 항목 |
| `../revision-draft-2026-12-17/` | 조항별 변경 전후와 근거, 계정 삭제 안내 수정안 |
| `final-candidates/ko/` | 이용약관·처리방침·계정 삭제 안내·동의 문구 최종 승인 후보(한국어, 생성본) |
| `status-2026-12-20.md` | 구현 대조, 불일치 M1~M7, 테스트 결과 |
| `legal-sources.md` | 확인한 법령 시행일과 미확인 목록 |
| `translation-status.md`, `qa/` | 17개 언어 상태와 기계 점검(`translation_qa.py`) |
| `rollout-plan.md` | PROD 반영 순서·호환·롤백 계획(미실행) |
| `prod-state-2026-12-20.md` | PROD 읽기 전용 조회 결과와 확인하지 못한 것 |
| `operations-procedures.md` | 이메일 문의 정리, 미분류 문의 검토, 표시·광고 기록, 운영자 조회·삭제 절차 초안 |
| `terms_o1.py` | 약관 8조 운영자 계정 삭제 조항(17개 언어), `terms_build.py`가 사용 |
| `qa/generate_final_candidates.py` | `final-candidates/ko` 재생성 |
| `translations/export_reference_map.py` | 웹 참고 번역용 조회 맵(→ `apps/web/scripts/generateReferenceTranslations.mjs`) |

## 게시 시 할 일 (승인 후)
1. `terms_build.py`를 확정 게시일로 실행.
2. 현행 `PublishedTerms.json`을 `ArchivedPublishedTerms.json` 앞에 넣고, 후보를 `PublishedTerms.json`으로 교체.
3. 검토를 마친 언어만 `approval`을 `approved`와 실제 검토 참조로 변경. 승인하지 않은 언어는 한국어로 대체.
4. `node apps/web/scripts/generateConsentDocuments.mjs`, `legalContent.ts`에 처리방침·계정 삭제 안내 반영, 테스트.
5. Backend(`Terms__CurrentVersion` 변경)와 Web을 같은 시각에 배포.

`legalContent.ts`와 `PublishedTerms.json`은 아직 바꾸지 않았습니다. 지금 바꾸면 다음 배포만으로 게시되고, `Terms__CurrentVersion`과 어긋나면 현행 동의가 깨집니다.

## 남은 것
- `decisions.md`의 항목 확정
- 한국어 원문이 확정·수정되면 `translations/changed-*.txt`를 맞추고 다시 생성 (웹 참고 번역은 원문이 바뀌면 한국어로 대체됨)
