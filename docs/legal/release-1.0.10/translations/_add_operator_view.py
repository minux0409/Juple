"""One-off patch (2026-12-20): adds the operator saved-link-view disclosure to privacy lines P12/P13 in all 16 AI translations
(translations/changed-*.txt), after the same sentences were added to the Korean source (docs_ko_build.py). AI translation, pending review."""
import glob, io
S12 = {
 "en": " When needed for member support or report handling, an operator with Owner permission can view, read-only, the title, address, memo, saved time and Collections of the links a member has saved. Addresses are shown masked and the original address is checked separately; every such view is recorded in the access log. A Collection lock protects against other users and does not apply to this operator view. Operators do not open, edit or delete the links.",
 "ja": "会員サポートや通報の処理に必要な場合、Owner 権限の運営者は、会員が保存したリンクのタイトル、アドレス、メモ、保存日時、含まれるコレクションを閲覧専用で確認できます。アドレスはマスクして表示し、元のアドレスは別途確認します。閲覧した事実はアクセス記録に残ります。コレクションのロックは他の利用者に対する保護であり、この運営者の閲覧には適用されません。運営者はリンクを開いたり、編集・削除したりしません。",
 "zh-Hans": "为会员支持或举报处理所需时，具有 Owner 权限的运营人员可以只读方式查看会员保存的链接的标题、地址、备注、保存时间和所属合集。地址以遮蔽方式显示，原始地址需另行确认，查看行为会记录在访问记录中。合集锁定是针对其他用户的保护，不适用于运营人员的这种查看。运营人员不会打开、修改或删除链接。",
 "zh-Hant": "為會員支援或檢舉處理所需時，具有 Owner 權限的營運人員可以唯讀方式查看會員儲存的連結的標題、網址、備註、儲存時間和所屬合集。網址以遮蔽方式顯示，原始網址需另行確認，查看行為會記錄在存取記錄中。合集鎖定是針對其他使用者的保護，不適用於營運人員的這種查看。營運人員不會開啟、修改或刪除連結。",
 "es": " Cuando es necesario para la atención al miembro o el tratamiento de denuncias, un operador con permiso de Owner puede consultar, en solo lectura, el título, la dirección, la nota, la hora de guardado y las colecciones de los enlaces que un miembro ha guardado. Las direcciones se muestran enmascaradas y la dirección original se comprueba aparte; cada consulta queda registrada en el registro de acceso. El bloqueo de una colección protege frente a otros usuarios y no se aplica a esta consulta del operador. Los operadores no abren, editan ni eliminan los enlaces.",
 "fr": " Lorsque c’est nécessaire pour l’assistance aux membres ou le traitement des signalements, un exploitant disposant du droit Owner peut consulter, en lecture seule, le titre, l’adresse, la note, l’heure d’enregistrement et les collections des liens enregistrés par un membre. Les adresses sont affichées masquées et l’adresse d’origine est vérifiée séparément ; chaque consultation est consignée dans le journal d’accès. Le verrouillage d’une collection protège vis-à-vis des autres utilisateurs et ne s’applique pas à cette consultation par l’exploitant. Les exploitants n’ouvrent, ne modifient ni ne suppriment les liens.",
 "de": " Wenn es für den Mitglieder-Support oder die Bearbeitung von Meldungen erforderlich ist, kann ein Betreiber mit Owner-Berechtigung Titel, Adresse, Notiz, Speicherzeit und Sammlungen der von einem Mitglied gespeicherten Links schreibgeschützt einsehen. Adressen werden maskiert angezeigt, die Originaladresse wird gesondert geprüft; jede Einsicht wird im Zugriffsprotokoll festgehalten. Die Sperre einer Sammlung schützt vor anderen Nutzern und gilt nicht für diese Einsicht durch den Betreiber. Betreiber öffnen, bearbeiten oder löschen die Links nicht.",
 "it": " Quando necessario per l’assistenza ai membri o la gestione delle segnalazioni, un operatore con autorizzazione Owner può consultare, in sola lettura, titolo, indirizzo, nota, ora di salvataggio e raccolte dei link salvati da un membro. Gli indirizzi sono mostrati in forma mascherata e l’indirizzo originale viene verificato separatamente; ogni consultazione è registrata nel registro degli accessi. Il blocco di una raccolta protegge dagli altri utenti e non si applica a questa consultazione dell’operatore. Gli operatori non aprono, modificano né eliminano i link.",
 "pt-BR": " Quando necessário para o suporte aos membros ou o tratamento de denúncias, um operador com permissão de Owner pode consultar, somente leitura, o título, o endereço, a nota, o horário de salvamento e as coleções dos links salvos por um membro. Os endereços são exibidos mascarados e o endereço original é verificado separadamente; cada consulta fica registrada no registro de acesso. O bloqueio de uma coleção protege contra outros usuários e não se aplica a esta consulta do operador. Os operadores não abrem, editam nem excluem os links.",
 "vi": " Khi cần cho việc hỗ trợ thành viên hoặc xử lý báo cáo, người vận hành có quyền Owner có thể xem ở chế độ chỉ đọc tiêu đề, địa chỉ, ghi chú, thời điểm lưu và các bộ sưu tập của những liên kết mà thành viên đã lưu. Địa chỉ được hiển thị dưới dạng che bớt và địa chỉ gốc được kiểm tra riêng; mọi lần xem đều được ghi vào nhật ký truy cập. Khóa bộ sưu tập bảo vệ trước những người dùng khác và không áp dụng cho việc xem này của người vận hành. Người vận hành không mở, sửa hay xóa liên kết.",
 "th": " เมื่อจำเป็นสำหรับการช่วยเหลือสมาชิกหรือการจัดการรายงาน ผู้ดำเนินการที่มีสิทธิ์ Owner สามารถดูแบบอ่านอย่างเดียวได้ ได้แก่ ชื่อ ที่อยู่ บันทึก เวลาที่บันทึก และคอลเลกชันของลิงก์ที่สมาชิกบันทึกไว้ ที่อยู่จะแสดงแบบปกปิดบางส่วนและตรวจสอบที่อยู่ต้นฉบับแยกต่างหาก ทุกครั้งที่ดูจะมีบันทึกการเข้าถึง การล็อกคอลเลกชันเป็นการป้องกันผู้ใช้อื่นและไม่ใช้กับการดูของผู้ดำเนินการนี้ ผู้ดำเนินการจะไม่เปิด แก้ไข หรือลบลิงก์",
 "id": " Bila diperlukan untuk dukungan anggota atau penanganan laporan, operator dengan izin Owner dapat melihat, hanya-baca, judul, alamat, catatan, waktu penyimpanan, dan koleksi dari tautan yang disimpan anggota. Alamat ditampilkan dalam bentuk tersamarkan dan alamat aslinya diperiksa secara terpisah; setiap kali dilihat, hal itu dicatat dalam catatan akses. Kunci koleksi melindungi dari pengguna lain dan tidak berlaku untuk peninjauan oleh operator ini. Operator tidak membuka, mengedit, atau menghapus tautan.",
 "ru": " Если это необходимо для поддержки участников или обработки жалоб, оператор с правом Owner может просматривать в режиме только для чтения название, адрес, заметку, время сохранения и коллекции ссылок, сохранённых участником. Адреса показываются в скрытом виде, исходный адрес проверяется отдельно; каждый просмотр фиксируется в журнале доступа. Блокировка коллекции защищает от других пользователей и не действует на такой просмотр оператором. Операторы не открывают, не изменяют и не удаляют ссылки.",
 "tr": " Üye desteği veya şikâyet işlemleri için gerektiğinde, Owner yetkisine sahip bir işletmeci, bir üyenin kaydettiği bağlantıların başlığını, adresini, notunu, kaydedilme zamanını ve koleksiyonlarını salt okunur olarak görüntüleyebilir. Adresler maskelenmiş gösterilir ve özgün adres ayrıca kontrol edilir; her görüntüleme erişim kaydına işlenir. Koleksiyon kilidi diğer kullanıcılara karşı bir korumadır ve işletmecinin bu görüntülemesi için geçerli değildir. İşletmeciler bağlantıları açmaz, düzenlemez veya silmez.",
 "ar": " عند الحاجة لدعم الأعضاء أو معالجة البلاغات، يمكن لمشغّل يملك صلاحية Owner الاطلاع، للقراءة فقط، على عنوان الروابط التي حفظها العضو وعنوانها وملاحظتها ووقت حفظها والمجموعات التي تضمّها. تُعرض العناوين مُخفاة جزئيًا ويُتحقق من العنوان الأصلي بشكل منفصل، ويُسجَّل كل اطلاع في سجل الوصول. قفل المجموعة حماية من المستخدمين الآخرين ولا ينطبق على اطلاع المشغّل هذا. لا يفتح المشغّلون الروابط ولا يعدّلونها ولا يحذفونها.",
 "hi": " सदस्य सहायता या रिपोर्ट की कार्रवाई के लिए ज़रूरी होने पर, Owner अनुमति वाला संचालक किसी सदस्य द्वारा सहेजे गए लिंक का शीर्षक, पता, मेमो, सहेजने का समय और उनके कलेक्शन केवल-पढ़ने के रूप में देख सकता है। पते छिपे हुए रूप में दिखाए जाते हैं और मूल पता अलग से जाँचा जाता है; हर बार देखे जाने का रिकॉर्ड एक्सेस लॉग में रखा जाता है। कलेक्शन लॉक अन्य उपयोगकर्ताओं से सुरक्षा है और संचालक के इस अवलोकन पर लागू नहीं होता। संचालक लिंक को न खोलते हैं, न संपादित करते हैं, न हटाते हैं।",
}
S13 = {
 "en": ", viewing a member's saved links for member support and report handling (an access record is kept)",
 "ja": "、会員サポートと通報処理のための保存リンクの閲覧(アクセス記録を残します)",
 "zh-Hans": "、为会员支持和举报处理而查看已保存链接(会留下访问记录)",
 "zh-Hant": "、為會員支援和檢舉處理而查看已儲存連結(會留下存取記錄)",
 "es": ", consulta de los enlaces guardados de un miembro para la atención al miembro y el tratamiento de denuncias (se conserva un registro de acceso)",
 "fr": ", consultation des liens enregistrés d’un membre pour l’assistance aux membres et le traitement des signalements (un journal d’accès est conservé)",
 "de": ", Einsicht in die gespeicherten Links eines Mitglieds für den Mitglieder-Support und die Bearbeitung von Meldungen (ein Zugriffsprotokoll wird geführt)",
 "it": ", consultazione dei link salvati di un membro per l’assistenza ai membri e la gestione delle segnalazioni (viene conservato un registro degli accessi)",
 "pt-BR": ", consulta dos links salvos de um membro para o suporte aos membros e o tratamento de denúncias (é mantido um registro de acesso)",
 "vi": ", xem các liên kết đã lưu của thành viên để hỗ trợ thành viên và xử lý báo cáo (có lưu nhật ký truy cập)",
 "th": " การดูลิงก์ที่สมาชิกบันทึกไว้เพื่อช่วยเหลือสมาชิกและจัดการรายงาน (มีการเก็บบันทึกการเข้าถึง)",
 "id": ", melihat tautan tersimpan anggota untuk dukungan anggota dan penanganan laporan (catatan akses disimpan)",
 "ru": ", просмотр сохранённых ссылок участника для поддержки участников и обработки жалоб (ведётся журнал доступа)",
 "tr": ", üye desteği ve şikâyet işlemleri için bir üyenin kaydettiği bağlantıların görüntülenmesi (erişim kaydı tutulur)",
 "ar": "، والاطلاع على الروابط المحفوظة للعضو لدعم الأعضاء ومعالجة البلاغات (يُحتفظ بسجل وصول)",
 "hi": ", सदस्य सहायता और रिपोर्ट की कार्रवाई के लिए सदस्य के सहेजे गए लिंक देखना (एक्सेस रिकॉर्ड रखा जाता है)",
}
CJK = {"ja", "zh-Hans", "zh-Hant"}
for path in sorted(glob.glob("translations/changed-*.txt")):
    out, lang = [], None
    for line in io.open(path, encoding="utf-8").read().split("\n"):
        if line.startswith("## "):
            lang = line[3:]
        elif lang and line.startswith("P12 "):
            assert S12[lang].strip() not in line, "already patched"
            line = line + ("" if lang in CJK else "") + (S12[lang] if lang not in CJK else S12[lang])
        elif lang and line.startswith("P13 "):
            line = line.rstrip() + S13[lang]
        out.append(line)
    io.open(path, "w", encoding="utf-8", newline="\n").write("\n".join(out))
print("patched")
