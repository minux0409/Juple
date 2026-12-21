import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Linking, ScrollView, Text, View } from 'react-native';
import { Pressable } from '../components/Pressable';
import { SafeAreaView } from 'react-native-safe-area-context';
import { SideInsetFrame } from '../components/SideInsetFrame';
import { AppModal } from '../components/AppModal';
import { legalLinks } from '../config/legalLinks';
import { ChevronIcon } from '../icons/ChevronIcon';
import { CheckIcon } from '../icons/CheckIcon';
import { colors, minTouchTarget, radii, spacing, themedStyles } from '../theme/tokens';
import { JupleBrandMark } from '../components/JupleBrandMark';
import type { PublishedTermsDocument } from './termsDocument';
import { legalDocumentLink, legalFallbackNotices, legalLanguage } from '../i18n/legalDocumentPolicy';

type Document = 'terms' | 'privacy';

interface TermsAgreementScreenProps {
  readonly document?: PublishedTermsDocument | null;
  readonly isSaving: boolean;
  readonly saveFailed: boolean;
  /** Both required agreements were given: the screen's 다음. */
  readonly onAccept: () => void;
  /** No approved text in the app language: the person chooses to read and agree to the Korean original instead (never automatic). */
  readonly onReadKoreanOriginal?: () => void;
  /** A link shared from another app is waiting: say that it is kept until the agreement is given. */
  readonly hasPendingShare?: boolean;
  /**
   * Shows the detail inside this screen instead of a system modal: on iOS the mid-session Agreement lives in a full-window overlay,
   * which a modal cannot be presented from.
   */
  readonly inlineDetail?: boolean;
}

/**
 * The first screen after a successful sign-in until the CURRENT Terms are accepted (before the tutorial and Home). Two required
 * agreements - the Terms of Service and the collection and use of personal information - each with its detail; "all" checks both.
 * There is no skip and no way around it (no X, no back to the app): 다음 stays disabled until both are checked. One acceptance (the Terms version) is recorded
 * by the server for the account, so another device or a later sign-in never asks again.
 */
export function TermsAgreementScreen({ isSaving, saveFailed, onAccept, onReadKoreanOriginal, document, hasPendingShare, inlineDetail }: TermsAgreementScreenProps) {
  const { t, i18n } = useTranslation();
  const [termsChecked, setTermsChecked] = useState(false);
  const [privacyChecked, setPrivacyChecked] = useState(false);
  const [detail, setDetail] = useState<Document | null>(null);
  const [ageChecked, setAgeChecked] = useState(false);
  const allChecked = termsChecked && privacyChecked && ageChecked && !!document?.canAccept;

  const toggleAll = () => {
    const next = !allChecked;
    setTermsChecked(next);
    setPrivacyChecked(next);
    setAgeChecked(next);
  };

  const openFull = (url: string | null) => {
    if (url) {
      Linking.openURL(url).catch(() => undefined);
    }
  };

  return (
    // The side insets come from the frame (start / end): a SafeAreaView left / right edge is swapped in an RTL launch. The inline
    // detail below covers this SafeAreaView, so it is inside them too.
    <SideInsetFrame style={styles.screen}>
      <SafeAreaView edges={['top', 'bottom']} style={styles.screen} testID="terms-agreement-screen">
        <ScrollView contentContainerStyle={styles.content} style={styles.scroll}>
          <JupleBrandMark size="medium" style={styles.brand} />
          <Text accessibilityRole="header" style={styles.title}>{t('agreement.title')}</Text>
          <Text style={styles.subtitle}>{t('agreement.subtitle')}</Text>
          {hasPendingShare ? <Text accessibilityRole="alert" style={styles.subtitle} testID="agreement-pending-share">{t('agreement.shareTermsRequired')}</Text> : null}
          {/* One notice, not two: a Korean fallback already says why (below); "not ready" is only for a document with no other explanation. */}
          {document && !document.canAccept && document.language === document.requestedLanguage ? <Text accessibilityRole="alert" style={styles.subtitle}>{t('agreement.documentUnavailable')}</Text> : null}
          {document && !document.canAccept && document.requestedLanguage !== 'ko' && onReadKoreanOriginal ? (
            <Pressable accessibilityRole="button" disabled={isSaving} onPress={onReadKoreanOriginal} style={styles.koreanOriginal} testID="agreement-korean-original">
              <Text style={styles.fullLinkLabel}>{t('agreement.readKoreanOriginal')}</Text>
            </Pressable>
          ) : null}
          {document && document.canAccept && document.language === 'ko' && i18n.resolvedLanguage !== 'ko' ? (
            <Text style={styles.subtitle} testID="agreement-korean-original-selected">{t('agreement.koreanOriginalSelected')}</Text>
          ) : null}
          {document && document.language !== document.requestedLanguage ? <Text style={[styles.subtitle, document.requestedLanguage === 'ar' ? styles.rtlText : styles.ltrText]}>{legalFallbackNotices[legalLanguage(document.requestedLanguage)]}</Text> : null}

          <Pressable
            accessibilityRole="checkbox"
            accessibilityState={{ checked: allChecked, disabled: isSaving }}
            disabled={isSaving}
            onPress={toggleAll}
            style={[styles.row, styles.allRow]}
            testID="agreement-all"
          >
            <View style={[styles.box, allChecked && styles.boxChecked]}>{allChecked ? <CheckIcon color={colors.surface} size={14} /> : null}</View>
            <Text style={styles.allLabel}>{t('agreement.agreeAll')}</Text>
          </Pressable>

          <View style={styles.divider} />

          <AgreementRow
            checked={termsChecked}
            detailLabel={t('agreement.viewDetail')}
            disabled={isSaving}
            label={t('agreement.required', { name: t('agreement.termsName') })}
            onDetail={() => setDetail('terms')}
            onToggle={() => setTermsChecked(value => !value)}
            testID="agreement-terms"
          />
          <AgreementRow
            checked={privacyChecked}
            detailLabel={t('agreement.viewDetail')}
            disabled={isSaving}
            label={t('agreement.required', { name: t('agreement.privacyName') })}
            onDetail={() => setDetail('privacy')}
            onToggle={() => setPrivacyChecked(value => !value)}
            testID="agreement-privacy"
          />

          <AgreementRow
            checked={ageChecked}
            detailLabel={t('agreement.viewDetail')}
            disabled={isSaving}
            label={t('agreement.required', { name: t('agreement.ageConfirmation') })}
            onDetail={() => setDetail('terms')}
            onToggle={() => setAgeChecked(value => !value)}
            testID="agreement-age"
          />

          {saveFailed ? (
            <Text accessibilityLiveRegion="polite" style={styles.error} testID="agreement-error">{t('safety.termsSaveFailed')}</Text>
          ) : null}
        </ScrollView>

        <View style={styles.footer}>
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ disabled: !allChecked || isSaving, busy: isSaving }}
            disabled={!allChecked || isSaving}
            onPress={onAccept}
            style={[styles.next, (!allChecked || isSaving) && styles.nextDisabled]}
            testID="agreement-next"
          >
            {isSaving ? <ActivityIndicator color={colors.onBrand} /> : <Text style={styles.nextLabel}>{t('agreement.next')}</Text>}
          </Pressable>
        </View>

        {inlineDetail ? (
          detail !== null ? (
            <SafeAreaView edges={['top', 'bottom']} style={styles.inlineDetail} testID="agreement-detail">
              <ScrollView contentContainerStyle={styles.content} style={styles.scroll}>
                {detail === 'privacy' ? <PrivacyDetail /> : <TermsDetail document={document} />}
              </ScrollView>
              <View style={styles.footer}>
                <Pressable
                  accessibilityRole="link"
                  onPress={() => openFull(legalDocumentLink(detail === 'privacy' ? legalLinks.privacyUrl : legalLinks.termsUrl, document?.requestedLanguage ?? i18n.resolvedLanguage ?? i18n.language, detail === 'terms' ? document?.version : undefined))}
                  style={styles.fullLink}
                  testID="agreement-detail-full"
                >
                  <Text style={styles.fullLinkLabel}>{detail === 'privacy' ? t('safety.termsViewPrivacy') : t('safety.termsViewTerms')}</Text>
                </Pressable>
                <Pressable accessibilityRole="button" onPress={() => setDetail(null)} style={styles.fullLink} testID="agreement-detail-close">
                  <Text style={styles.fullLinkLabel}>{t('common.close')}</Text>
                </Pressable>
              </View>
            </SafeAreaView>
          ) : null
        ) : (
          <AppModal
            onClose={() => setDetail(null)}
            size="large"
            testID="agreement-detail"
            title={detail === 'privacy' ? t('agreement.privacyName') : t('agreement.termsName')}
            visible={detail !== null}
            footer={
              <Pressable
                accessibilityRole="link"
                onPress={() => openFull(legalDocumentLink(detail === 'privacy' ? legalLinks.privacyUrl : legalLinks.termsUrl, document?.requestedLanguage ?? i18n.resolvedLanguage ?? i18n.language, detail === 'terms' ? document?.version : undefined))}
                style={styles.fullLink}
                testID="agreement-detail-full"
              >
                <Text style={styles.fullLinkLabel}>{detail === 'privacy' ? t('safety.termsViewPrivacy') : t('safety.termsViewTerms')}</Text>
              </Pressable>
            }
          >
            <ScrollView style={styles.detailScroll}>
              {detail === 'privacy' ? <PrivacyDetail /> : <TermsDetail document={document} />}
            </ScrollView>
          </AppModal>
        )}
      </SafeAreaView>
    </SideInsetFrame>
  );
}

function AgreementRow({
  checked,
  disabled,
  label,
  detailLabel,
  onToggle,
  onDetail,
  testID,
}: {
  readonly checked: boolean;
  readonly disabled: boolean;
  readonly label: string;
  readonly detailLabel: string;
  readonly onToggle: () => void;
  readonly onDetail: () => void;
  readonly testID: string;
}) {
  return (
    <View style={styles.row}>
      <Pressable
        accessibilityRole="checkbox"
        accessibilityState={{ checked, disabled }}
        disabled={disabled}
        onPress={onToggle}
        style={styles.rowMain}
        testID={testID}
      >
        <View style={[styles.box, checked && styles.boxChecked]}>{checked ? <CheckIcon color={colors.surface} size={14} /> : null}</View>
        <Text style={styles.rowLabel}>{label}</Text>
      </Pressable>
      <Pressable
        accessibilityLabel={detailLabel}
        accessibilityRole="button"
        disabled={disabled}
        hitSlop={8}
        onPress={onDetail}
        style={styles.detailButton}
        testID={`${testID}-detail`}
      >
        <ChevronIcon color={colors.textSecondary} direction="right" size={20} />
      </Pressable>
    </View>
  );
}

function Section({ title, children, direction }: { readonly title: string; readonly children: string; readonly direction?: 'rtl' | 'ltr' }) {
  const textDirection = direction === 'rtl' ? styles.rtlText : direction === 'ltr' ? styles.ltrText : undefined;
  return (
    <View style={styles.section}>
      <Text style={[styles.sectionTitle, textDirection]}>{title}</Text>
      <Text style={[styles.sectionBody, textDirection]}>{children}</Text>
    </View>
  );
}

function TermsDetail({ document }: { readonly document?: PublishedTermsDocument | null }) {
  if (!document) return null;
  return (
    <View>
      <Text>{document.version} · {document.language}</Text>
      <Section direction={document.language === 'ar' ? 'rtl' : 'ltr'} title={document.document.title}>{document.document.intro}</Section>
      {document.document.sections.map(section => (
        <Section direction={document.language === 'ar' ? 'rtl' : 'ltr'} key={section.id} title={section.title}>
          {section.blocks.map(block => block.kind === 'p' ? block.text : block.items.join('\n')).join('\n\n')}
        </Section>
      ))}
    </View>
  );
}

/** The itemized collection-and-use notice: what, why, how long, and the right to refuse - the same facts as the published privacy policy. */
function PrivacyDetail() {
  const { t } = useTranslation();
  return (
    <View>
      <Section title={t('agreement.privacy.itemsTitle')}>{t('agreement.privacy.itemsBody')}</Section>
      <Section title={t('agreement.privacy.purposeTitle')}>{t('agreement.privacy.purposeBody')}</Section>
      <Section title={t('agreement.privacy.retentionTitle')}>{t('agreement.privacy.retentionBody')}</Section>
      <Section title={t('agreement.privacy.refusalTitle')}>{t('agreement.privacy.refusalBody')}</Section>
    </View>
  );
}

/** The leading inset of every agreement row (the 전체동의 card's padding too) - see allRow / rowMain. */
const CHECK_ROW_INSET = spacing.md;

const styles = themedStyles(() => ({
  rtlText: { writingDirection: 'rtl', textAlign: 'right' },
  ltrText: { writingDirection: 'ltr', textAlign: 'left' },
  screen: { backgroundColor: colors.surface, flex: 1 },
  scroll: { flex: 1 },
  content: { alignSelf: 'center', maxWidth: 560, paddingHorizontal: spacing.xl, paddingBottom: spacing.lg, width: '100%' },
  brand: { marginTop: spacing.xl },
  title: { color: colors.textPrimary, fontSize: 28, fontWeight: '800', marginTop: spacing.lg },
  subtitle: { color: colors.textSecondary, fontSize: 15, lineHeight: 22, marginBottom: spacing.xl, marginTop: spacing.sm },
  row: { alignItems: 'center', flexDirection: 'row', minHeight: minTouchTarget + 8 },
  // The 전체동의 card's inner padding and the single rows' leading inset are ONE value, so every check box sits on the same vertical
  // line (same centre X) and every label starts at the same X - the card's grey fill no longer shifts its box inwards.
  allRow: { backgroundColor: colors.surfaceMuted, borderRadius: radii.md, paddingHorizontal: CHECK_ROW_INSET },
  rowMain: { alignItems: 'center', flex: 1, flexDirection: 'row', gap: spacing.sm, minHeight: minTouchTarget + 8, paddingStart: CHECK_ROW_INSET },
  rowLabel: { color: colors.textPrimary, flexShrink: 1, fontSize: 15, lineHeight: 21 },
  allLabel: { color: colors.textPrimary, flexShrink: 1, fontSize: 16, fontWeight: '700', marginStart: spacing.sm },
  divider: { backgroundColor: colors.divider, height: 1, marginVertical: spacing.md },
  box: { alignItems: 'center', borderColor: colors.inputBorder, borderRadius: 12, borderWidth: 2, height: 24, justifyContent: 'center', width: 24 },
  boxChecked: { backgroundColor: colors.brand, borderColor: colors.brandText },
  detailButton: { alignItems: 'center', height: minTouchTarget, justifyContent: 'center', width: minTouchTarget },
  error: { color: colors.dangerText, fontSize: 14, marginTop: spacing.md },
  footer: { alignSelf: 'center', maxWidth: 560, paddingBottom: spacing.lg, paddingHorizontal: spacing.xl, width: '100%' },
  next: { alignItems: 'center', backgroundColor: colors.brand, borderRadius: radii.xl, justifyContent: 'center', minHeight: minTouchTarget + 8, paddingHorizontal: spacing.md },
  nextDisabled: { opacity: 0.4 },
  nextLabel: { color: colors.onBrand, fontSize: 16, fontWeight: '700', textAlign: 'center' },
  detailScroll: { flexShrink: 1 },
  inlineDetail: { backgroundColor: colors.surface, bottom: 0, left: 0, position: 'absolute', right: 0, top: 0 },
  section: { marginBottom: spacing.md },
  sectionTitle: { color: colors.textPrimary, fontSize: 15, fontWeight: '700' },
  sectionBody: { color: colors.textPrimary, fontSize: 14, lineHeight: 21, marginTop: spacing.xs },
  fullLink: { alignItems: 'center', justifyContent: 'center', minHeight: minTouchTarget },
  koreanOriginal: { alignItems: 'center', borderColor: colors.brandText, borderRadius: radii.md, borderWidth: 1, justifyContent: 'center', marginBottom: spacing.lg, minHeight: minTouchTarget, paddingHorizontal: spacing.md },
  fullLinkLabel: { color: colors.brandText, fontSize: 15, fontWeight: '600' },
}));
