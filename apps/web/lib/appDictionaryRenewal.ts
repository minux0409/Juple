import type { AppLanguage } from './appI18n.ts';

/**
 * Web-only strings of the Web renewal (the collapsible side bar, the selection hint, the membership plans block), written in every
 * one of the 17 languages - unlike the older Web-only strings (Korean / English, appDictionary.ts), a new Web-only string is never left
 * to fall back to English. Strings the mobile app already has are NOT here: they come from the mobile locale files
 * (appI18nMobileKeys.ts).
 */
export interface RenewalStrings {
  readonly webHelpSelectionBody: string;
  /** The side bar's own button (collapse it to icons / expand it again). */
  readonly sidebarCollapse: string;
  readonly sidebarExpand: string;
  /** The tooltip of a card's selection check: what a click and a Shift+click do. */
  readonly selectionToggleHint: string;
  /** 멤버십: the heading of the two plans (monthly / yearly) that the apps sell. */
  readonly membershipPlansHeading: string;
  /** 멤버십: why no price is shown on the Web (prices come from each store, inside the app). */
  readonly membershipPlansInAppNote: string;
  /** 멤버십 (not subscribed): subscribing happens only in the mobile app; the Web sells nothing. */
  readonly membershipGetInApp: string;
  /** Google / Apple sign-in: the only two buttons of the sign-in page, and the e-mail row of 계정. */
  readonly continueWithGoogle: string;
  readonly continueWithApple: string;
  readonly signInEmailLabel: string;
}

export const RENEWAL_STRINGS: Readonly<Record<AppLanguage, RenewalStrings>> = {
  ko: {
    webHelpSelectionBody: '링크나 컬렉션 카드의 선택 체크를 누른 뒤 다른 항목을 선택하세요. 데스크톱에서는 Shift+클릭으로 범위를 선택할 수 있습니다. 하단 메뉴는 선택한 항목과 권한에 따라 달라집니다. 전체 선택과 선택 종료를 사용할 수 있으며, 일부 작업이 실패하면 실패한 항목은 선택 상태로 남습니다.',
    sidebarCollapse: '사이드바 접기',
    sidebarExpand: '사이드바 펼치기',
    selectionToggleHint: '선택 · Shift+클릭으로 범위 선택',
    membershipPlansHeading: '멤버십 플랜',
    membershipPlansInAppNote: '가격은 Juple 앱에서 이용 중인 스토어(Google Play, App Store) 기준으로 표시돼요.',
    membershipGetInApp: 'Juple 멤버십은 모바일 앱에서 구독할 수 있어요.',
    continueWithGoogle: 'Google로 계속하기',
    continueWithApple: 'Apple로 계속하기',
    signInEmailLabel: '로그인 이메일',
  },
  en: {
    webHelpSelectionBody: 'Use the selection check on a link or collection card, then choose other items. On desktop, Shift+click selects a range. The bottom menu depends on the selected items and your permissions. You can select all or exit selection. If some operations fail, the failed items remain selected.',
    sidebarCollapse: 'Collapse sidebar',
    sidebarExpand: 'Expand sidebar',
    selectionToggleHint: 'Select · Shift+click to select a range',
    membershipPlansHeading: 'Membership plans',
    membershipPlansInAppNote: 'Prices are shown in the Juple app, from your store (Google Play or the App Store).',
    membershipGetInApp: 'You can subscribe to Juple Membership in the mobile app.',
    continueWithGoogle: 'Continue with Google',
    continueWithApple: 'Continue with Apple',
    signInEmailLabel: 'Sign-in email',
  },
  ja: {
    webHelpSelectionBody: 'リンクやコレクションのカードの選択チェックを押してから、他の項目を選択します。パソコンではShift+クリックで範囲を選択できます。下部のメニューは選択した項目と権限によって異なります。すべて選択と選択終了を利用でき、一部の操作に失敗した場合は失敗した項目の選択が残ります。',
    sidebarCollapse: 'サイドバーを折りたたむ',
    sidebarExpand: 'サイドバーを展開',
    selectionToggleHint: '選択 · Shift+クリックで範囲選択',
    membershipPlansHeading: 'メンバーシッププラン',
    membershipPlansInAppNote: '価格はJupleアプリで、ご利用のストア（Google Play、App Store）に基づいて表示されます。',
    membershipGetInApp: 'Jupleメンバーシップはモバイルアプリで登録できます。',
    continueWithGoogle: 'Googleで続行',
    continueWithApple: 'Appleで続ける',
    signInEmailLabel: 'ログインメール',
  },
  'zh-Hans': {
    webHelpSelectionBody: '点击链接或收藏集卡片上的选择标记，再选择其他项目。在电脑上可用 Shift+点击选择范围。底部菜单会根据所选项目和权限变化。可以全选或退出选择；若部分操作失败，失败的项目会保持选中。',
    sidebarCollapse: '收起侧边栏',
    sidebarExpand: '展开侧边栏',
    selectionToggleHint: '选择 · Shift+点击可选择范围',
    membershipPlansHeading: '会员方案',
    membershipPlansInAppNote: '价格会在 Juple 应用中按你使用的商店（Google Play、App Store）显示。',
    membershipGetInApp: '你可以在移动应用中订阅 Juple 会员。',
    continueWithGoogle: '使用 Google 继续',
    continueWithApple: '通过 Apple 继续',
    signInEmailLabel: '登录邮箱',
  },
  'zh-Hant': {
    webHelpSelectionBody: '點擊連結或收藏集卡片上的選取標記，再選取其他項目。在電腦上可用 Shift+點擊選取範圍。底部選單會依所選項目與權限變化。可以全選或結束選取；若部分操作失敗，失敗的項目會保持選取。',
    sidebarCollapse: '收合側邊欄',
    sidebarExpand: '展開側邊欄',
    selectionToggleHint: '選取 · Shift+點按可選取範圍',
    membershipPlansHeading: '會員方案',
    membershipPlansInAppNote: '價格會在 Juple 應用程式中依你使用的商店（Google Play、App Store）顯示。',
    membershipGetInApp: '你可以在行動應用程式中訂閱 Juple 會員。',
    continueWithGoogle: '使用 Google 繼續',
    continueWithApple: '透過 Apple 繼續',
    signInEmailLabel: '登入電子郵件',
  },
  es: {
    webHelpSelectionBody: 'Usa la marca de selección de una tarjeta de enlace o colección y elige otros elementos. En un ordenador, Mayús+clic selecciona un rango. El menú inferior depende de los elementos y tus permisos. Puedes seleccionar todo o salir de la selección. Si alguna operación falla, los elementos afectados siguen seleccionados.',
    sidebarCollapse: 'Contraer barra lateral',
    sidebarExpand: 'Expandir barra lateral',
    selectionToggleHint: 'Seleccionar · Mayús+clic para seleccionar un rango',
    membershipPlansHeading: 'Planes de membresía',
    membershipPlansInAppNote: 'Los precios se muestran en la app de Juple, según tu tienda (Google Play o App Store).',
    membershipGetInApp: 'Puedes suscribirte a la membresía de Juple en la app móvil.',
    continueWithGoogle: 'Continuar con Google',
    continueWithApple: 'Continuar con Apple',
    signInEmailLabel: 'Correo de inicio de sesión',
  },
  fr: {
    webHelpSelectionBody: 'Utilisez la coche de sélection d’une carte de lien ou de collection, puis choisissez d’autres éléments. Sur ordinateur, Maj+clic sélectionne une plage. Le menu inférieur dépend des éléments et de vos droits. Vous pouvez tout sélectionner ou quitter la sélection. Les éléments dont l’opération échoue restent sélectionnés.',
    sidebarCollapse: 'Réduire la barre latérale',
    sidebarExpand: 'Développer la barre latérale',
    selectionToggleHint: 'Sélectionner · Maj+clic pour sélectionner une plage',
    membershipPlansHeading: "Formules d'abonnement",
    membershipPlansInAppNote: "Les prix sont affichés dans l'app Juple, selon votre boutique (Google Play ou App Store).",
    membershipGetInApp: "Vous pouvez vous abonner à l'abonnement Juple dans l'app mobile.",
    continueWithGoogle: 'Continuer avec Google',
    continueWithApple: 'Continuer avec Apple',
    signInEmailLabel: 'E-mail de connexion',
  },
  de: {
    webHelpSelectionBody: 'Nutzen Sie die Auswahlmarkierung einer Link- oder Sammlungskarte und wählen Sie weitere Einträge. Am Computer wählen Sie mit Umschalt+Klick einen Bereich. Das untere Menü hängt von den Einträgen und Ihren Berechtigungen ab. Sie können alles auswählen oder die Auswahl beenden. Fehlgeschlagene Einträge bleiben ausgewählt.',
    sidebarCollapse: 'Seitenleiste einklappen',
    sidebarExpand: 'Seitenleiste ausklappen',
    selectionToggleHint: 'Auswählen · Umschalt+Klick wählt einen Bereich',
    membershipPlansHeading: 'Mitgliedschaftspläne',
    membershipPlansInAppNote: 'Die Preise werden in der Juple-App angezeigt, je nach deinem Store (Google Play oder App Store).',
    membershipGetInApp: 'Die Juple-Mitgliedschaft kannst du in der mobilen App abonnieren.',
    continueWithGoogle: 'Mit Google fortfahren',
    continueWithApple: 'Mit Apple fortfahren',
    signInEmailLabel: 'Anmelde-E-Mail',
  },
  it: {
    webHelpSelectionBody: 'Usa il segno di selezione su una scheda di link o raccolta, poi scegli altri elementi. Sul computer, Maiusc+clic seleziona un intervallo. Il menu in basso dipende dagli elementi e dai permessi. Puoi selezionare tutto o uscire dalla selezione. Gli elementi per cui l’operazione non riesce restano selezionati.',
    sidebarCollapse: 'Comprimi barra laterale',
    sidebarExpand: 'Espandi barra laterale',
    selectionToggleHint: 'Seleziona · Maiusc+clic per selezionare un intervallo',
    membershipPlansHeading: 'Piani di abbonamento',
    membershipPlansInAppNote: "I prezzi sono mostrati nell'app Juple, in base al tuo store (Google Play o App Store).",
    membershipGetInApp: "Puoi abbonarti all'abbonamento Juple nell'app mobile.",
    continueWithGoogle: 'Continua con Google',
    continueWithApple: 'Continua con Apple',
    signInEmailLabel: 'Email di accesso',
  },
  'pt-BR': {
    webHelpSelectionBody: 'Use a marca de seleção de um cartão de link ou coleção e escolha outros itens. No computador, Shift+clique seleciona um intervalo. O menu inferior depende dos itens e das suas permissões. Você pode selecionar tudo ou sair da seleção. Se alguma operação falhar, os itens afetados continuam selecionados.',
    sidebarCollapse: 'Recolher barra lateral',
    sidebarExpand: 'Expandir barra lateral',
    selectionToggleHint: 'Selecionar · Shift+clique para selecionar um intervalo',
    membershipPlansHeading: 'Planos de assinatura',
    membershipPlansInAppNote: 'Os preços aparecem no app Juple, de acordo com a sua loja (Google Play ou App Store).',
    membershipGetInApp: 'Você pode assinar a assinatura Juple no app móvel.',
    continueWithGoogle: 'Continuar com o Google',
    continueWithApple: 'Continuar com a Apple',
    signInEmailLabel: 'E-mail de login',
  },
  vi: {
    webHelpSelectionBody: 'Nhấn dấu chọn trên thẻ liên kết hoặc bộ sưu tập rồi chọn các mục khác. Trên máy tính, Shift+nhấp chọn một phạm vi. Menu phía dưới phụ thuộc vào các mục và quyền của bạn. Bạn có thể chọn tất cả hoặc thoát chế độ chọn. Nếu một số thao tác thất bại, các mục đó vẫn được chọn.',
    sidebarCollapse: 'Thu gọn thanh bên',
    sidebarExpand: 'Mở rộng thanh bên',
    selectionToggleHint: 'Chọn · Shift+nhấp để chọn một dải',
    membershipPlansHeading: 'Gói thành viên',
    membershipPlansInAppNote: 'Giá được hiển thị trong ứng dụng Juple, theo cửa hàng bạn dùng (Google Play hoặc App Store).',
    membershipGetInApp: 'Bạn có thể đăng ký gói thành viên Juple trong ứng dụng di động.',
    continueWithGoogle: 'Tiếp tục với Google',
    continueWithApple: 'Tiếp tục với Apple',
    signInEmailLabel: 'Email đăng nhập',
  },
  th: {
    webHelpSelectionBody: 'กดเครื่องหมายเลือกบนการ์ดลิงก์หรือคอลเลกชัน แล้วเลือกรายการอื่น บนคอมพิวเตอร์ใช้ Shift+คลิกเพื่อเลือกช่วงได้ เมนูด้านล่างจะขึ้นอยู่กับรายการที่เลือกและสิทธิ์ของคุณ คุณสามารถเลือกทั้งหมดหรือออกจากการเลือกได้ หากบางรายการทำงานไม่สำเร็จ รายการนั้นจะยังคงถูกเลือกอยู่',
    sidebarCollapse: 'ยุบแถบด้านข้าง',
    sidebarExpand: 'ขยายแถบด้านข้าง',
    selectionToggleHint: 'เลือก · Shift+คลิกเพื่อเลือกเป็นช่วง',
    membershipPlansHeading: 'แพ็กเกจสมาชิก',
    membershipPlansInAppNote: 'ราคาจะแสดงในแอป Juple ตามสโตร์ที่คุณใช้ (Google Play หรือ App Store)',
    membershipGetInApp: 'คุณสามารถสมัครสมาชิก Juple ได้ในแอปบนมือถือ',
    continueWithGoogle: 'ดำเนินการต่อด้วย Google',
    continueWithApple: 'ดำเนินการต่อด้วย Apple',
    signInEmailLabel: 'อีเมลสำหรับเข้าสู่ระบบ',
  },
  id: {
    webHelpSelectionBody: 'Gunakan tanda pilih pada kartu tautan atau koleksi, lalu pilih item lainnya. Di komputer, Shift+klik memilih rentang. Menu bawah bergantung pada item dan izin Anda. Anda dapat memilih semua atau keluar dari pemilihan. Jika sebagian operasi gagal, item yang gagal tetap dipilih.',
    sidebarCollapse: 'Ciutkan bilah samping',
    sidebarExpand: 'Luaskan bilah samping',
    selectionToggleHint: 'Pilih · Shift+klik untuk memilih rentang',
    membershipPlansHeading: 'Paket keanggotaan',
    membershipPlansInAppNote: 'Harga ditampilkan di aplikasi Juple, sesuai toko Anda (Google Play atau App Store).',
    membershipGetInApp: 'Anda dapat berlangganan keanggotaan Juple di aplikasi seluler.',
    continueWithGoogle: 'Lanjutkan dengan Google',
    continueWithApple: 'Lanjutkan dengan Apple',
    signInEmailLabel: 'Email login',
  },
  ru: {
    webHelpSelectionBody: 'Нажмите отметку выбора на карточке ссылки или коллекции, затем выберите другие элементы. На компьютере Shift+щелчок выделяет диапазон. Нижнее меню зависит от элементов и ваших прав. Можно выбрать всё или выйти из режима выбора. Если операция не удалась, соответствующие элементы остаются выбранными.',
    sidebarCollapse: 'Свернуть боковую панель',
    sidebarExpand: 'Развернуть боковую панель',
    selectionToggleHint: 'Выбрать · Shift+щелчок — выбрать диапазон',
    membershipPlansHeading: 'Тарифы подписки',
    membershipPlansInAppNote: 'Цены показываются в приложении Juple — по данным вашего магазина (Google Play или App Store).',
    membershipGetInApp: 'Подписаться на членство Juple можно в мобильном приложении.',
    continueWithGoogle: 'Продолжить с Google',
    continueWithApple: 'Продолжить с Apple',
    signInEmailLabel: 'Эл. почта для входа',
  },
  tr: {
    webHelpSelectionBody: 'Bir bağlantı veya koleksiyon kartındaki seçim işaretini kullanın, ardından diğer öğeleri seçin. Bilgisayarda Shift+tıklama ile aralık seçebilirsiniz. Alt menü, öğelere ve izinlerinize göre değişir. Tümünü seçebilir veya seçimden çıkabilirsiniz. Başarısız işlemlerin öğeleri seçili kalır.',
    sidebarCollapse: 'Kenar çubuğunu daralt',
    sidebarExpand: 'Kenar çubuğunu genişlet',
    selectionToggleHint: 'Seç · Aralık seçmek için Shift+tıklayın',
    membershipPlansHeading: 'Üyelik planları',
    membershipPlansInAppNote: "Fiyatlar Juple uygulamasında, kullandığınız mağazaya göre (Google Play veya App Store) gösterilir.",
    membershipGetInApp: 'Juple üyeliğine mobil uygulamadan abone olabilirsiniz.',
    continueWithGoogle: 'Google ile devam et',
    continueWithApple: 'Apple ile Devam Et',
    signInEmailLabel: 'Giriş e-postası',
  },
  ar: {
    webHelpSelectionBody: 'اضغط علامة التحديد على بطاقة رابط أو مجموعة، ثم حدد عناصر أخرى. على الكمبيوتر يمكنك تحديد نطاق باستخدام Shift مع النقر. تعتمد القائمة السفلية على العناصر وصلاحياتك. يمكنك تحديد الكل أو إنهاء التحديد. إذا فشلت بعض العمليات، تبقى عناصرها محددة.',
    sidebarCollapse: 'طي الشريط الجانبي',
    sidebarExpand: 'توسيع الشريط الجانبي',
    selectionToggleHint: 'تحديد · Shift+نقرة لتحديد نطاق',
    membershipPlansHeading: 'خطط العضوية',
    membershipPlansInAppNote: 'تظهر الأسعار في تطبيق Juple حسب متجرك (Google Play أو App Store).',
    membershipGetInApp: 'يمكنك الاشتراك في عضوية Juple من تطبيق الجوال.',
    continueWithGoogle: 'المتابعة باستخدام Google',
    continueWithApple: 'الاستمرار باستخدام Apple',
    signInEmailLabel: 'البريد الإلكتروني لتسجيل الدخول',
  },
  hi: {
    webHelpSelectionBody: 'लिंक या संग्रह कार्ड के चयन चिह्न को दबाएँ, फिर अन्य आइटम चुनें। कंप्यूटर पर Shift+क्लिक से एक रेंज चुन सकते हैं। नीचे का मेनू चुने गए आइटम और आपकी अनुमतियों पर निर्भर करता है। आप सभी चुन सकते हैं या चयन बंद कर सकते हैं। कुछ कार्रवाइयाँ विफल होने पर वे आइटम चुने रहते हैं।',
    sidebarCollapse: 'साइडबार छोटा करें',
    sidebarExpand: 'साइडबार बड़ा करें',
    selectionToggleHint: 'चुनें · रेंज चुनने के लिए Shift+क्लिक करें',
    membershipPlansHeading: 'सदस्यता प्लान',
    membershipPlansInAppNote: 'कीमतें Juple ऐप में आपके स्टोर (Google Play या App Store) के अनुसार दिखाई जाती हैं।',
    membershipGetInApp: 'आप Juple सदस्यता की सदस्यता मोबाइल ऐप में ले सकते हैं।',
    continueWithGoogle: 'Google के साथ जारी रखें',
    continueWithApple: 'Apple से जारी रखें',
    signInEmailLabel: 'साइन-इन ईमेल',
  },
};
