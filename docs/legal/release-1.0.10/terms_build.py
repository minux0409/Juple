"""Terms for the 1.0.10 release: builds the publish package from the current published Terms. Publishes nothing.

  python docs/legal/release-1.0.10/terms_build.py --version 2027-01-05 [--out DIR] [--apply-approvals FILE]

Writes PublishedTerms.candidate.json (PublishedTerms.json format): the revised Korean text plus 16 translations, each
approval.status = "pending" (the runtime ignores a pending translation and shows the Korean original). --version is the
revision date (= document.updated = Terms__CurrentVersion); the effective date in the text is the same day.
Only the changed items are new translations; the rest comes from the reviewed 2026-11-27 candidate. All translations
are AI work, not legal or native review."""
import argparse
import copy
import hashlib
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
sys.path.insert(0, HERE)
from terms_o1 import O1  # noqa: E402  operator-initiated account deletion clause, 17 languages
SOURCE = os.path.join(ROOT, "backend/src/Juple.Application/Safety/PublishedTerms.json")
BASE = os.path.join(HERE, "..", "translations-2026-11-27", "approvedTranslations.candidate.json")

# Order: intro, accounts(3), owner settings, private link, links that remain, blocking(3), report result,
# trial ledger, measures, account restriction, appeal sentence, effective, previous terms
KEYS = "intro a1 a2 a3 s1 s2 s3 b1 b2 b3 report ledger m1 m2 appeal effective previous".split()

NEW = {}
NEW["ko"] = [
    "이 약관은 Juple 앱과 웹(로그인해 이용하는 웹 서비스와 공유 링크 페이지)의 이용 조건을 설명합니다. 서비스를 이용하면 이 약관에 따르는 것으로 봅니다.",
    "계정은 Google 또는 Apple 계정으로 로그인해 만듭니다.",
    "이전 버전의 앱에서는 Microsoft Entra External ID를 통한 기존 로그인 방식(이메일 주소와 비밀번호 등)을 아직 이용할 수 있으며, 이 방식은 종료 전에 안내합니다.",
    "로그인에 사용하는 계정(Google·Apple 계정, 기존 방식의 이메일 계정과 비밀번호)의 보안은 이용자가 관리합니다. 로그인 방식이 다르면 이메일 주소가 같아도 서로 다른 Juple 계정입니다.",
    "컬렉션 소유자는 초대, 참여 승인, 공용 컬렉션 설정, 비밀번호, 참여자 권한(읽기 전용 / 승인 후 추가 / 링크 추가)을 정합니다.",
    "컬렉션에는 만들 때부터 비공개 링크가 있습니다. 비공개 링크를 받은 사람은 참여를 요청할 수 있고 소유자가 승인해야 참여합니다. 공용 컬렉션을 켜면 링크를 아는 누구나 컬렉션 이름과 링크의 제목·주소·자동 미리보기를 볼 수 있습니다.",
    "참여자가 컬렉션에 추가해 확정된 링크는 그 참여자가 나가거나 제거되어도 남습니다. 참여자가 그 링크를 직접 삭제하거나 계정을 삭제하면 컬렉션에서도 사라집니다.",
    "다른 이용자를 차단할 수 있고, 설정의 \"차단한 사용자\"에서 해제할 수 있습니다. 차단하면 서로가 추가한 링크가 함께 쓰는 컬렉션에서 보이지 않고, 친구 요청·초대·참여 요청과 승인 등 상호작용이 제한되며, 차단한 사람의 댓글과 반응은 나에게 보이지 않습니다.",
    "상대가 소유한 컬렉션에 참여 중일 때 상대를 차단하면 그 컬렉션에서 나가게 되며, 차단을 해제해도 다시 참여되지는 않습니다. 내 컬렉션의 참여자를 차단해도 참여자에서 제거되지는 않습니다.",
    "차단은 링크나 댓글을 삭제하지 않습니다. 로그인하지 않고 보는 공개 링크에는 차단이 적용되지 않습니다.",
    "접수된 신고는 Juple 담당자가 검토하며, 신고하신 분의 정보는 신고 대상에게 알리지 않습니다. 처리가 끝나면 신고를 검토했다는 사실을 알려 드릴 수 있으며, 상대에게 취한 조치의 내용은 알리지 않습니다.",
    "계정을 삭제한 뒤 다시 가입해도 무료 체험은 새로 시작되지 않으며, 처음 받은 체험 기간 중 남은 시간만 이용할 수 있습니다. 이를 위해 Juple은 로그인 계정 식별자(기존 이메일 로그인 방식은 이메일 주소 포함)로 만든, 원래 값으로 되돌릴 수 없는 값과 체험 기간을 체험 종료 후 24개월 동안 보관합니다(개인정보처리방침).",
    "경고 안내, 해당 링크를 컬렉션에서 제거, 컬렉션 삭제",
    "계정 이용 제한: 로그인, 열람, 안내 확인, 데이터 내보내기·삭제, 계정 삭제, 문의, 신고·차단은 할 수 있고 그 밖의 변경은 제한됩니다.",
    "조치에 이의가 있으면 고객센터로 문의할 수 있습니다.",
    "이 약관은 {E}부터 시행합니다.",
    "종전 약관(2026년 11월 27일·10월 25일 개정)과 동의 원문(2026년 10월 14일)은 이 페이지에서 계속 열람할 수 있습니다.",
]
NEW["en"] = [
    "These Terms describe the conditions for using the Juple app and the web (the signed-in web service and the pages for shared links). By using the service, you are deemed to accept these Terms.",
    "You create an account by signing in with a Google or Apple account.",
    "Earlier versions of the app can still use the earlier sign-in through Microsoft Entra External ID (such as an email address and password); we will announce it before that method ends.",
    "You are responsible for the security of the account you sign in with (your Google or Apple account, or the email account and password of the earlier method). Different sign-in methods are different Juple accounts, even with the same email address.",
    "The owner of a collection decides invitations, approval of participation, the public collection setting, the password and participant permissions (read-only / add after approval / add links).",
    "A collection has a private link from the moment it is created. Someone who receives the private link can ask to join, and joins only when the owner approves. When the public collection setting is on, anyone who knows the link can see the collection’s name and each link’s title, address and automatic preview.",
    "Links a participant added to a collection and that were confirmed remain after that participant leaves or is removed. They disappear from the collection if the participant deletes those links or their account.",
    "You can block other users and unblock them under “Blocked users” in settings. When you block someone, the links each of you added are hidden from the other in shared collections, interactions such as friend requests, invitations, join requests and approvals are restricted, and the comments and reactions of the person you blocked are hidden from you.",
    "If you block the owner of a collection you take part in, you leave that collection, and unblocking does not add you back. Blocking a participant of your own collection does not remove them from it.",
    "Blocking does not delete links or comments. It does not apply to public links viewed without signing in.",
    "Reports received are reviewed by Juple staff, and the reporter’s information is not disclosed to the person reported. When a report has been handled, we may tell you that it was reviewed; we do not disclose what action was taken against the other person.",
    "If you delete your account and sign up again, the free trial does not start over; you can use only the time remaining from the trial period you originally received. For this purpose, Juple keeps a value derived from your sign-in account identifier (including the email address for the earlier email sign-in) that cannot be converted back to the original values, together with the trial period, for 24 months after the trial ends (see the Privacy Policy).",
    "Sending a warning, removing the link concerned from a collection, or deleting a collection",
    "Restriction of the account: you can still sign in, view content, read notices, export and delete your data, delete your account, contact us, report and block; other changes are restricted.",
    "If you disagree with a measure, you can contact the Customer Center.",
    "These Terms take effect on {E}.",
    "The previous Terms (revised November 27, 2026 and October 25, 2026) and the original consent text (October 14, 2026) remain available to read on this page.",
]
NEW["ja"] = [
    "この規約は、Juple アプリとウェブ(ログインして利用するウェブサービスと共有リンクのページ)の利用条件を定めるものです。サービスを利用した場合、この規約に従うものとみなします。",
    "アカウントは Google または Apple アカウントでログインして作成します。",
    "以前のバージョンのアプリでは、Microsoft Entra External ID による従来のログイン方式(メールアドレスとパスワードなど)を引き続き利用できます。この方式を終了する前にお知らせします。",
    "ログインに使用するアカウント(Google・Apple アカウント、従来方式のメールアカウントとパスワード)のセキュリティは利用者が管理します。ログイン方式が異なる場合、メールアドレスが同じでも別の Juple アカウントになります。",
    "コレクションの所有者は、招待、参加の承認、公開コレクションの設定、パスワード、参加者の権限(閲覧のみ / 承認後に追加 / リンク追加)を決定します。",
    "コレクションには作成時から非公開リンクがあります。非公開リンクを受け取った人は参加をリクエストでき、所有者が承認した場合に参加します。公開コレクションをオンにすると、リンクを知っている人は誰でもコレクション名と各リンクのタイトル・アドレス・自動プレビューを見ることができます。",
    "参加者がコレクションに追加して確定したリンクは、その参加者が退出または削除されても残ります。参加者がそのリンクを削除するか、アカウントを削除すると、コレクションからも消えます。",
    "他の利用者をブロックでき、設定の「ブロックしたユーザー」から解除できます。ブロックすると、互いに追加したリンクは共有コレクションで表示されなくなり、友達リクエスト・招待・参加リクエストと承認などのやり取りが制限され、ブロックした相手のコメントとリアクションは自分に表示されません。",
    "相手が所有するコレクションに参加しているときに相手をブロックすると、そのコレクションから退出します。ブロックを解除しても再参加にはなりません。自分のコレクションの参加者をブロックしても、参加者からは削除されません。",
    "ブロックしてもリンクやコメントは削除されません。ログインせずに見る公開リンクにはブロックは適用されません。",
    "受け付けた通報は Juple の担当者が確認し、通報した方の情報は通報対象者に知らせません。対応が終わると、通報を確認したことをお知らせする場合がありますが、相手に対して取った措置の内容はお知らせしません。",
    "アカウントを削除して再登録しても無料体験は新たに始まらず、最初に付与された体験期間のうち残りの時間のみ利用できます。このため Juple は、ログインアカウントの識別子(従来のメールログイン方式ではメールアドレスを含む)から作成した、元の値に戻すことのできない値と体験期間を、体験終了後24か月間保管します(プライバシーポリシー)。",
    "警告の通知、該当リンクのコレクションからの削除、コレクションの削除",
    "アカウントの利用制限: ログイン、閲覧、通知の確認、データのエクスポート・削除、アカウントの削除、お問い合わせ、通報・ブロックは可能で、その他の変更は制限されます。",
    "措置に異議がある場合は、カスタマーセンターにお問い合わせいただけます。",
    "この規約は{E}から施行します。",
    "従前の規約(2026年11月27日・10月25日改定)と同意原文(2026年10月14日)は、このページで引き続き閲覧できます。",
]
NEW["zh-Hans"] = [
    "本条款说明 Juple 应用和网页(登录后使用的网页服务及共享链接页面)的使用条件。使用本服务即视为同意遵守本条款。",
    "使用 Google 或 Apple 账户登录即可创建账户。",
    "旧版应用仍可使用通过 Microsoft Entra External ID 进行的原有登录方式(如电子邮件地址和密码),该方式停止前将另行通知。",
    "用于登录的账户(Google、Apple 账户,或原有方式的电子邮件账户和密码)的安全由用户自行负责。登录方式不同时,即使电子邮件地址相同,也属于不同的 Juple 账户。",
    "合集所有者决定邀请、加入审批、公开合集设置、密码以及参与者权限(只读 / 审批后添加 / 添加链接)。",
    "合集自创建时起即有私密链接。收到私密链接的人可以申请加入,经所有者批准后才能加入。开启公开合集后,任何知道链接的人都可以查看合集名称以及链接的标题、地址和自动预览。",
    "参与者添加到合集并已确认的链接,在该参与者退出或被移除后仍会保留。参与者删除该链接或删除账户时,链接也会从合集中消失。",
    "可以屏蔽其他用户,并可在设置的“已屏蔽的用户”中解除。屏蔽后,双方添加的链接在共用合集中互不可见,好友请求、邀请、加入申请与审批等互动受到限制,您也看不到被屏蔽者的评论和回应。",
    "在您参与对方所拥有的合集时屏蔽对方,您将退出该合集,解除屏蔽也不会自动重新加入。屏蔽自己合集中的参与者不会将其从参与者中移除。",
    "屏蔽不会删除链接或评论。屏蔽不适用于未登录查看的公开链接。",
    "收到的举报由 Juple 工作人员审核,举报人的信息不会告知被举报人。处理完成后,我们可能告知您该举报已经审核,但不会告知对对方采取了何种措施。",
    "删除账户后重新注册,免费体验不会重新开始,只能使用最初获得的体验期间内的剩余时间。为此,Juple 会将由登录账户标识符(原有电子邮件登录方式包括电子邮件地址)生成、无法还原为原始值的值以及体验期间,在体验结束后保存 24 个月(参见隐私政策)。",
    "发出警告、将相关链接从合集中移除、删除合集",
    "限制账户使用:仍可登录、查看、确认通知、导出和删除数据、删除账户、咨询、举报和屏蔽,其他更改受到限制。",
    "对措施有异议时,可以联系客户中心。",
    "本条款自 {E} 起施行。",
    "此前的条款(2026 年 11 月 27 日、10 月 25 日修订)和同意原文(2026 年 10 月 14 日)仍可在本页面查阅。",
]
NEW["zh-Hant"] = [
    "本條款說明 Juple 應用程式與網頁(登入後使用的網頁服務及分享連結頁面)的使用條件。使用本服務即視為同意遵守本條款。",
    "使用 Google 或 Apple 帳號登入即可建立帳號。",
    "舊版應用程式仍可使用透過 Microsoft Entra External ID 的原有登入方式(如電子郵件地址與密碼),該方式停止前將另行通知。",
    "用於登入的帳號(Google、Apple 帳號,或原有方式的電子郵件帳號與密碼)的安全由使用者自行負責。登入方式不同時,即使電子郵件地址相同,也屬於不同的 Juple 帳號。",
    "收藏集擁有者決定邀請、加入審核、公開收藏集設定、密碼以及參與者權限(唯讀 / 審核後新增 / 新增連結)。",
    "收藏集自建立時起即有私人連結。收到私人連結的人可以申請加入,經擁有者核准後才能加入。開啟公開收藏集後,任何知道連結的人都可以檢視收藏集名稱以及連結的標題、網址與自動預覽。",
    "參與者新增至收藏集並已確認的連結,在該參與者退出或被移除後仍會保留。參與者刪除該連結或刪除帳號時,連結也會從收藏集中消失。",
    "可以封鎖其他使用者,並可在設定的「已封鎖的使用者」中解除。封鎖後,雙方新增的連結在共用收藏集中互相看不到,好友邀請、協作邀請、加入申請與核准等互動受到限制,您也看不到被封鎖者的留言與回應。",
    "在您參與對方所擁有的收藏集時封鎖對方,您將退出該收藏集,解除封鎖也不會自動重新加入。封鎖自己收藏集中的參與者不會將其從參與者中移除。",
    "封鎖不會刪除連結或留言。封鎖不適用於未登入檢視的公開連結。",
    "收到的檢舉由 Juple 工作人員審查,檢舉人的資訊不會告知被檢舉人。處理完成後,我們可能告知您該檢舉已經審查,但不會告知對對方採取了何種措施。",
    "刪除帳號後重新註冊,免費體驗不會重新開始,只能使用最初取得的體驗期間內的剩餘時間。為此,Juple 會將由登入帳號識別碼(原有電子郵件登入方式包括電子郵件地址)產生、無法還原為原始值的值以及體驗期間,在體驗結束後保存 24 個月(參見隱私權政策)。",
    "發出警告、將相關連結從收藏集中移除、刪除收藏集",
    "限制帳號使用:仍可登入、檢視、確認通知、匯出與刪除資料、刪除帳號、詢問、檢舉與封鎖,其他變更受到限制。",
    "對措施有異議時,可以聯絡客戶中心。",
    "本條款自 {E} 起施行。",
    "先前的條款(2026 年 11 月 27 日、10 月 25 日修訂)與同意原文(2026 年 10 月 14 日)仍可在本頁面查閱。",
]
NEW["es"] = [
    "Estos Términos describen las condiciones de uso de la app Juple y de la web (el servicio web con inicio de sesión y las páginas de enlaces compartidos). Al usar el servicio, se considera que aceptas estos Términos.",
    "La cuenta se crea iniciando sesión con una cuenta de Google o de Apple.",
    "Las versiones anteriores de la app todavía pueden usar el acceso anterior mediante Microsoft Entra External ID (por ejemplo, correo y contraseña); lo anunciaremos antes de que ese método termine.",
    "Eres responsable de la seguridad de la cuenta con la que inicias sesión (tu cuenta de Google o Apple, o el correo y la contraseña del método anterior). Métodos de acceso distintos son cuentas de Juple distintas, aunque el correo sea el mismo.",
    "El propietario de una colección decide las invitaciones, la aprobación de participación, el ajuste de colección pública, la contraseña y los permisos de los participantes (solo lectura / añadir tras aprobación / añadir enlaces).",
    "Una colección tiene un enlace privado desde que se crea. Quien recibe el enlace privado puede pedir unirse y solo se une cuando el propietario lo aprueba. Si la colección pública está activada, cualquiera que conozca el enlace puede ver el nombre de la colección y el título, la dirección y la vista previa automática de cada enlace.",
    "Los enlaces que un participante añadió a una colección y quedaron confirmados permanecen aunque ese participante salga o sea eliminado. Desaparecen de la colección si el participante borra esos enlaces o su cuenta.",
    "Puedes bloquear a otros usuarios y desbloquearlos en «Usuarios bloqueados», en los ajustes. Al bloquear, los enlaces que cada uno añadió dejan de ser visibles para el otro en las colecciones compartidas, se limitan interacciones como las solicitudes de amistad, las invitaciones y las solicitudes y aprobaciones de participación, y no ves los comentarios ni las reacciones de la persona bloqueada.",
    "Si bloqueas al propietario de una colección en la que participas, sales de ella, y desbloquear no te vuelve a añadir. Bloquear a un participante de tu propia colección no lo elimina de ella.",
    "El bloqueo no borra enlaces ni comentarios. No se aplica a los enlaces públicos que se ven sin iniciar sesión.",
    "Las denuncias recibidas las revisa el personal de Juple, y la información de quien denuncia no se comunica a la persona denunciada. Cuando se haya tramitado, podemos informarte de que la denuncia fue revisada; no comunicamos qué medida se tomó con la otra persona.",
    "Si eliminas tu cuenta y vuelves a registrarte, la prueba gratuita no empieza de nuevo; solo puedes usar el tiempo restante del periodo de prueba que recibiste originalmente. Para ello, Juple conserva un valor generado a partir del identificador de tu cuenta de inicio de sesión (incluida la dirección de correo en el acceso anterior por correo), que no puede revertirse a los valores originales, junto con el periodo de prueba, durante 24 meses después de que termine la prueba (Política de privacidad).",
    "Enviar una advertencia, quitar de una colección el enlace afectado o eliminar una colección",
    "Limitación de la cuenta: puedes iniciar sesión, consultar contenido, leer avisos, exportar y eliminar tus datos, eliminar tu cuenta, contactarnos, denunciar y bloquear; los demás cambios quedan restringidos.",
    "Si no estás de acuerdo con una medida, puedes contactar con el Centro de ayuda.",
    "Estos Términos entran en vigor el {E}.",
    "Los Términos anteriores (revisados el 27 de noviembre y el 25 de octubre de 2026) y el texto original de consentimiento (14 de octubre de 2026) siguen disponibles para su consulta en esta página.",
]
NEW["fr"] = [
    "Les présentes Conditions décrivent les conditions d’utilisation de l’application Juple et du web (le service web avec connexion et les pages des liens partagés). En utilisant le service, vous êtes réputé accepter les présentes Conditions.",
    "Le compte est créé en vous connectant avec un compte Google ou Apple.",
    "Les anciennes versions de l’application peuvent encore utiliser l’ancienne connexion via Microsoft Entra External ID (par exemple adresse e-mail et mot de passe) ; nous l’annoncerons avant que cette méthode ne prenne fin.",
    "La sécurité du compte avec lequel vous vous connectez (compte Google ou Apple, ou compte e-mail et mot de passe de l’ancienne méthode) relève de votre responsabilité. Des méthodes de connexion différentes correspondent à des comptes Juple différents, même avec la même adresse e-mail.",
    "Le propriétaire d’une collection décide des invitations, de l’approbation des participations, du réglage de collection publique, du mot de passe et des autorisations des participants (lecture seule / ajout après approbation / ajout de liens).",
    "Une collection dispose d’un lien privé dès sa création. La personne qui reçoit ce lien peut demander à participer et ne rejoint la collection qu’après approbation du propriétaire. Lorsque la collection publique est activée, toute personne connaissant le lien peut voir le nom de la collection ainsi que le titre, l’adresse et l’aperçu automatique de chaque lien.",
    "Les liens qu’un participant a ajoutés à une collection et qui ont été confirmés restent après son départ ou son retrait. Ils disparaissent de la collection si le participant supprime ces liens ou son compte.",
    "Vous pouvez bloquer d’autres utilisateurs et les débloquer depuis « Utilisateurs bloqués » dans les réglages. Après un blocage, les liens ajoutés par chacun sont masqués pour l’autre dans les collections partagées, les interactions telles que les demandes d’ami, les invitations et les demandes et approbations de participation sont limitées, et les commentaires et réactions de la personne bloquée vous sont masqués.",
    "Si vous bloquez le propriétaire d’une collection à laquelle vous participez, vous la quittez, et le déblocage ne vous y réintègre pas. Bloquer un participant de votre propre collection ne le retire pas.",
    "Le blocage ne supprime ni liens ni commentaires. Il ne s’applique pas aux liens publics consultés sans connexion.",
    "Les signalements reçus sont examinés par le personnel de Juple, et les informations de l’auteur du signalement ne sont pas communiquées à la personne signalée. Une fois le signalement traité, nous pouvons vous indiquer qu’il a été examiné ; nous ne communiquons pas la mesure prise à l’égard de l’autre personne.",
    "Si vous supprimez votre compte puis vous réinscrivez, l’essai gratuit ne recommence pas ; vous ne pouvez utiliser que le temps restant de la période d’essai initialement accordée. À cette fin, Juple conserve une valeur dérivée de l’identifiant de votre compte de connexion (y compris l’adresse e-mail pour l’ancienne connexion par e-mail), qui ne peut pas être reconvertie en valeurs d’origine, ainsi que la période d’essai, pendant 24 mois après la fin de l’essai (voir la Politique de confidentialité).",
    "Envoi d’un avertissement, retrait du lien concerné d’une collection ou suppression d’une collection",
    "Limitation du compte : vous pouvez toujours vous connecter, consulter les contenus, lire les avis, exporter et supprimer vos données, supprimer votre compte, nous contacter, signaler et bloquer ; les autres modifications sont limitées.",
    "Si vous contestez une mesure, vous pouvez contacter le Centre d’aide.",
    "Les présentes Conditions entrent en vigueur le {E}.",
    "Les Conditions précédentes (révisées les 27 novembre et 25 octobre 2026) et le texte original du consentement (14 octobre 2026) restent consultables sur cette page.",
]
NEW["de"] = [
    "Diese Bedingungen beschreiben die Bedingungen für die Nutzung der Juple-App und des Webs (des Webdienstes mit Anmeldung und der Seiten für geteilte Links). Mit der Nutzung des Dienstes gilt die Zustimmung zu diesen Bedingungen als erteilt.",
    "Ein Konto wird durch die Anmeldung mit einem Google- oder Apple-Konto erstellt.",
    "Ältere Versionen der App können die bisherige Anmeldung über Microsoft Entra External ID (etwa mit E-Mail-Adresse und Passwort) noch verwenden; bevor dieses Verfahren endet, informieren wir darüber.",
    "Für die Sicherheit des Kontos, mit dem du dich anmeldest (Google- oder Apple-Konto oder E-Mail-Konto und Passwort des bisherigen Verfahrens), bist du selbst verantwortlich. Unterschiedliche Anmeldeverfahren sind unterschiedliche Juple-Konten, auch bei gleicher E-Mail-Adresse.",
    "Die Eigentümerin bzw. der Eigentümer einer Sammlung legt Einladungen, die Freigabe von Teilnahmen, die Einstellung als öffentliche Sammlung, das Passwort und die Berechtigungen der Teilnehmenden fest (nur lesen / nach Freigabe hinzufügen / Links hinzufügen).",
    "Eine Sammlung hat von Anfang an einen privaten Link. Wer den privaten Link erhält, kann die Teilnahme anfragen und nimmt erst nach Freigabe durch die Eigentümerin bzw. den Eigentümer teil. Ist die öffentliche Sammlung eingeschaltet, kann jede Person, die den Link kennt, den Namen der Sammlung sowie Titel, Adresse und automatische Vorschau der Links sehen.",
    "Links, die Teilnehmende einer Sammlung hinzugefügt haben und die bestätigt sind, bleiben erhalten, wenn diese Personen die Sammlung verlassen oder entfernt werden. Sie verschwinden aus der Sammlung, wenn die Person diese Links oder ihr Konto löscht.",
    "Du kannst andere Nutzende blockieren und die Blockierung in den Einstellungen unter „Blockierte Personen“ aufheben. Nach dem Blockieren sind die von euch jeweils hinzugefügten Links in gemeinsamen Sammlungen füreinander ausgeblendet, Interaktionen wie Freundschaftsanfragen, Einladungen sowie Teilnahmeanfragen und Freigaben sind eingeschränkt, und Kommentare und Reaktionen der blockierten Person werden dir nicht angezeigt.",
    "Blockierst du die Eigentümerin bzw. den Eigentümer einer Sammlung, an der du teilnimmst, verlässt du diese Sammlung; das Aufheben der Blockierung fügt dich nicht wieder hinzu. Das Blockieren von Teilnehmenden deiner eigenen Sammlung entfernt sie nicht daraus.",
    "Das Blockieren löscht weder Links noch Kommentare. Für öffentliche Links, die ohne Anmeldung angesehen werden, gilt es nicht.",
    "Eingegangene Meldungen werden von Mitarbeitenden von Juple geprüft; die Angaben der meldenden Person werden der gemeldeten Person nicht mitgeteilt. Nach der Bearbeitung können wir mitteilen, dass die Meldung geprüft wurde; welche Maßnahme gegenüber der anderen Person getroffen wurde, teilen wir nicht mit.",
    "Wenn du dein Konto löschst und dich erneut registrierst, beginnt die kostenlose Testphase nicht neu; du kannst nur die verbleibende Zeit der ursprünglich erhaltenen Testphase nutzen. Zu diesem Zweck bewahrt Juple einen aus der Kennung deines Anmeldekontos (bei der bisherigen E-Mail-Anmeldung einschließlich der E-Mail-Adresse) erzeugten Wert, der nicht in die ursprünglichen Werte zurückverwandelt werden kann, zusammen mit der Testphase für 24 Monate nach Ende der Testphase auf (siehe Datenschutzerklärung).",
    "Verwarnung, Entfernen des betreffenden Links aus einer Sammlung oder Löschen einer Sammlung",
    "Einschränkung des Kontos: Anmelden, Ansehen, Mitteilungen lesen, Daten exportieren und löschen, Konto löschen, Kontakt aufnehmen, Melden und Blockieren bleiben möglich; andere Änderungen sind eingeschränkt.",
    "Wenn du mit einer Maßnahme nicht einverstanden bist, kannst du dich an das Kundencenter wenden.",
    "Diese Bedingungen treten am {E} in Kraft.",
    "Die bisherigen Bedingungen (Fassungen vom 27. November und 25. Oktober 2026) und der ursprüngliche Zustimmungstext (14. Oktober 2026) bleiben auf dieser Seite einsehbar.",
]
NEW["it"] = [
    "I presenti Termini descrivono le condizioni di utilizzo dell’app Juple e del web (il servizio web con accesso e le pagine dei link condivisi). Utilizzando il servizio, si considera che tu accetti i presenti Termini.",
    "L’account si crea accedendo con un account Google o Apple.",
    "Le versioni precedenti dell’app possono ancora usare il precedente accesso tramite Microsoft Entra External ID (ad esempio email e password); lo comunicheremo prima che tale metodo termini.",
    "La sicurezza dell’account con cui accedi (account Google o Apple, oppure email e password del metodo precedente) è sotto la tua responsabilità. Metodi di accesso diversi corrispondono ad account Juple diversi, anche con lo stesso indirizzo email.",
    "Il proprietario di una raccolta decide gli inviti, l’approvazione della partecipazione, l’impostazione di raccolta pubblica, la password e le autorizzazioni dei partecipanti (sola lettura / aggiunta dopo approvazione / aggiunta di link).",
    "Una raccolta ha un link privato fin dalla creazione. Chi riceve il link privato può chiedere di partecipare e partecipa solo dopo l’approvazione del proprietario. Se la raccolta pubblica è attiva, chiunque conosca il link può vedere il nome della raccolta e titolo, indirizzo e anteprima automatica di ogni link.",
    "I link che un partecipante ha aggiunto a una raccolta e che sono stati confermati restano anche se il partecipante esce o viene rimosso. Scompaiono dalla raccolta se il partecipante elimina quei link o il proprio account.",
    "Puoi bloccare altri utenti e sbloccarli da “Utenti bloccati” nelle impostazioni. Dopo il blocco, i link aggiunti da ciascuno sono nascosti all’altro nelle raccolte condivise, le interazioni come richieste di amicizia, inviti, richieste e approvazioni di partecipazione sono limitate e i commenti e le reazioni della persona bloccata non ti vengono mostrati.",
    "Se blocchi il proprietario di una raccolta a cui partecipi, esci da quella raccolta, e lo sblocco non ti aggiunge di nuovo. Bloccare un partecipante della tua raccolta non lo rimuove.",
    "Il blocco non elimina link né commenti. Non si applica ai link pubblici visualizzati senza accedere.",
    "Le segnalazioni ricevute vengono esaminate dal personale di Juple e le informazioni di chi segnala non vengono comunicate alla persona segnalata. Una volta gestita, potremmo informarti che la segnalazione è stata esaminata; non comunichiamo quale misura sia stata adottata verso l’altra persona.",
    "Se elimini l’account e ti registri di nuovo, la prova gratuita non ricomincia; puoi usare solo il tempo rimanente del periodo di prova ricevuto inizialmente. A tal fine Juple conserva un valore ricavato dall’identificatore del tuo account di accesso (compreso l’indirizzo email per il precedente accesso via email), che non può essere riconvertito nei valori originali, insieme al periodo di prova, per 24 mesi dopo la fine della prova (Informativa sulla privacy).",
    "Invio di un avvertimento, rimozione del link interessato da una raccolta o eliminazione di una raccolta",
    "Limitazione dell’account: puoi comunque accedere, consultare i contenuti, leggere gli avvisi, esportare ed eliminare i dati, eliminare l’account, contattarci, segnalare e bloccare; le altre modifiche sono limitate.",
    "Se non concordi con una misura, puoi contattare il Centro assistenza.",
    "I presenti Termini entrano in vigore il {E}.",
    "I Termini precedenti (revisioni del 27 novembre e del 25 ottobre 2026) e il testo originale del consenso (14 ottobre 2026) restano consultabili su questa pagina.",
]
NEW["pt-BR"] = [
    "Estes Termos descrevem as condições de uso do app Juple e da web (o serviço web com login e as páginas de links compartilhados). Ao usar o serviço, considera-se que você aceita estes Termos.",
    "A conta é criada ao entrar com uma conta do Google ou da Apple.",
    "Versões anteriores do app ainda podem usar o login anterior pelo Microsoft Entra External ID (como e-mail e senha); avisaremos antes que esse método seja encerrado.",
    "A segurança da conta com que você entra (conta Google ou Apple, ou o e-mail e a senha do método anterior) é de sua responsabilidade. Métodos de login diferentes são contas Juple diferentes, mesmo com o mesmo endereço de e-mail.",
    "O proprietário de uma coleção define os convites, a aprovação de participação, a opção de coleção pública, a senha e as permissões dos participantes (somente leitura / adicionar após aprovação / adicionar links).",
    "Uma coleção tem um link privado desde a criação. Quem recebe o link privado pode pedir para participar e só participa quando o proprietário aprova. Com a coleção pública ativada, qualquer pessoa que conheça o link pode ver o nome da coleção e o título, o endereço e a prévia automática de cada link.",
    "Os links que um participante adicionou a uma coleção e que foram confirmados permanecem mesmo que ele saia ou seja removido. Eles desaparecem da coleção se o participante excluir esses links ou a própria conta.",
    "Você pode bloquear outros usuários e desbloqueá-los em “Usuários bloqueados” nas configurações. Ao bloquear, os links que cada um adicionou ficam ocultos para o outro nas coleções compartilhadas, interações como pedidos de amizade, convites e pedidos e aprovações de participação são limitadas, e os comentários e reações da pessoa bloqueada não aparecem para você.",
    "Se você bloquear o proprietário de uma coleção da qual participa, sairá dela, e desbloquear não adiciona você de volta. Bloquear um participante da sua própria coleção não o remove.",
    "O bloqueio não exclui links nem comentários. Ele não se aplica a links públicos vistos sem login.",
    "As denúncias recebidas são analisadas pela equipe do Juple, e as informações de quem denunciou não são informadas à pessoa denunciada. Depois de tratada, podemos informar que a denúncia foi analisada; não informamos qual medida foi tomada em relação à outra pessoa.",
    "Se você excluir a conta e se cadastrar novamente, o teste gratuito não recomeça; você só pode usar o tempo restante do período de teste recebido originalmente. Para isso, o Juple guarda um valor gerado a partir do identificador da sua conta de login (incluindo o e-mail no login anterior por e-mail), que não pode ser revertido aos valores originais, junto com o período de teste, por 24 meses após o fim do teste (Política de Privacidade).",
    "Envio de advertência, remoção do link em questão de uma coleção ou exclusão de uma coleção",
    "Limitação da conta: você ainda pode entrar, ver conteúdo, ler avisos, exportar e excluir dados, excluir a conta, entrar em contato, denunciar e bloquear; outras alterações ficam restritas.",
    "Se você discordar de uma medida, pode falar com a Central de ajuda.",
    "Estes Termos entram em vigor em {E}.",
    "Os Termos anteriores (revisados em 27 de novembro e 25 de outubro de 2026) e o texto original do consentimento (14 de outubro de 2026) continuam disponíveis para consulta nesta página.",
]
NEW["vi"] = [
    "Điều khoản này mô tả các điều kiện sử dụng ứng dụng Juple và web (dịch vụ web có đăng nhập và các trang liên kết được chia sẻ). Khi sử dụng dịch vụ, bạn được coi là đồng ý tuân theo Điều khoản này.",
    "Tài khoản được tạo bằng cách đăng nhập với tài khoản Google hoặc Apple.",
    "Các phiên bản ứng dụng cũ vẫn có thể dùng cách đăng nhập cũ qua Microsoft Entra External ID (chẳng hạn email và mật khẩu); chúng tôi sẽ thông báo trước khi ngừng cách này.",
    "Bạn chịu trách nhiệm bảo mật tài khoản dùng để đăng nhập (tài khoản Google hoặc Apple, hoặc email và mật khẩu của cách cũ). Các cách đăng nhập khác nhau là các tài khoản Juple khác nhau, kể cả khi cùng địa chỉ email.",
    "Chủ sở hữu bộ sưu tập quyết định lời mời, phê duyệt tham gia, thiết lập bộ sưu tập công khai, mật khẩu và quyền của người tham gia (chỉ xem / thêm sau khi phê duyệt / thêm liên kết).",
    "Bộ sưu tập có liên kết riêng tư ngay từ khi tạo. Người nhận liên kết riêng tư có thể yêu cầu tham gia và chỉ tham gia khi chủ sở hữu phê duyệt. Khi bật bộ sưu tập công khai, bất kỳ ai biết liên kết đều có thể xem tên bộ sưu tập cùng tiêu đề, địa chỉ và bản xem trước tự động của từng liên kết.",
    "Các liên kết người tham gia đã thêm vào bộ sưu tập và đã được xác nhận vẫn còn khi người đó rời đi hoặc bị xóa khỏi bộ sưu tập. Chúng biến mất khỏi bộ sưu tập nếu người đó xóa liên kết hoặc xóa tài khoản.",
    "Bạn có thể chặn người dùng khác và bỏ chặn trong mục “Người dùng đã chặn” ở phần cài đặt. Khi chặn, liên kết mỗi bên đã thêm sẽ bị ẩn với bên kia trong các bộ sưu tập dùng chung, các tương tác như lời mời kết bạn, lời mời, yêu cầu và phê duyệt tham gia bị hạn chế, và bạn không thấy bình luận, phản hồi của người bị chặn.",
    "Nếu bạn chặn chủ sở hữu bộ sưu tập mà bạn đang tham gia, bạn sẽ rời bộ sưu tập đó, và bỏ chặn không tự thêm bạn lại. Chặn người tham gia bộ sưu tập của bạn không loại họ khỏi bộ sưu tập.",
    "Việc chặn không xóa liên kết hay bình luận. Việc chặn không áp dụng cho liên kết công khai xem khi chưa đăng nhập.",
    "Các báo cáo nhận được sẽ do nhân viên của Juple xem xét, và thông tin của người báo cáo không được thông báo cho người bị báo cáo. Sau khi xử lý, chúng tôi có thể cho bạn biết báo cáo đã được xem xét; chúng tôi không tiết lộ biện pháp áp dụng với người kia.",
    "Nếu xóa tài khoản rồi đăng ký lại, dùng thử miễn phí sẽ không bắt đầu lại; bạn chỉ có thể sử dụng thời gian còn lại của thời gian dùng thử đã nhận lần đầu. Vì mục đích này, Juple lưu giữ một giá trị được tạo từ mã định danh tài khoản đăng nhập (bao gồm địa chỉ email đối với cách đăng nhập email cũ), không thể khôi phục về giá trị gốc, cùng với thời gian dùng thử, trong 24 tháng sau khi dùng thử kết thúc (Chính sách quyền riêng tư).",
    "Gửi cảnh báo, gỡ liên kết liên quan khỏi bộ sưu tập hoặc xóa bộ sưu tập",
    "Hạn chế tài khoản: bạn vẫn có thể đăng nhập, xem nội dung, đọc thông báo, xuất và xóa dữ liệu, xóa tài khoản, liên hệ, báo cáo và chặn; các thay đổi khác bị hạn chế.",
    "Nếu không đồng ý với một biện pháp, bạn có thể liên hệ Trung tâm hỗ trợ.",
    "Điều khoản này có hiệu lực từ ngày {E}.",
    "Điều khoản trước đây (sửa đổi ngày 27 tháng 11 và 25 tháng 10 năm 2026) và văn bản đồng ý gốc (ngày 14 tháng 10 năm 2026) vẫn có thể được tra cứu trên trang này.",
]
NEW["th"] = [
    "ข้อกำหนดนี้อธิบายเงื่อนไขการใช้แอป Juple และเว็บ (บริการเว็บที่เข้าสู่ระบบและหน้าเว็บลิงก์ที่แชร์) เมื่อใช้บริการ จะถือว่าคุณยอมรับข้อกำหนดนี้",
    "สร้างบัญชีโดยเข้าสู่ระบบด้วยบัญชี Google หรือ Apple",
    "แอปเวอร์ชันก่อนยังใช้การเข้าสู่ระบบแบบเดิมผ่าน Microsoft Entra External ID ได้ (เช่น อีเมลและรหัสผ่าน) และเราจะแจ้งก่อนยุติวิธีนี้",
    "คุณเป็นผู้รับผิดชอบความปลอดภัยของบัญชีที่ใช้เข้าสู่ระบบ (บัญชี Google หรือ Apple หรืออีเมลและรหัสผ่านของวิธีเดิม) วิธีเข้าสู่ระบบที่ต่างกันถือเป็นบัญชี Juple คนละบัญชี แม้ใช้อีเมลเดียวกัน",
    "เจ้าของคอลเลกชันเป็นผู้กำหนดการเชิญ การอนุมัติการเข้าร่วม การตั้งค่าคอลเลกชันสาธารณะ รหัสผ่าน และสิทธิ์ของผู้เข้าร่วม (อ่านอย่างเดียว / เพิ่มหลังได้รับอนุมัติ / เพิ่มลิงก์)",
    "คอลเลกชันมีลิงก์ส่วนตัวตั้งแต่สร้าง ผู้ที่ได้รับลิงก์ส่วนตัวขอเข้าร่วมได้ และจะเข้าร่วมเมื่อเจ้าของอนุมัติ เมื่อเปิดคอลเลกชันสาธารณะ ทุกคนที่รู้ลิงก์จะเห็นชื่อคอลเลกชันและชื่อ ที่อยู่ และตัวอย่างอัตโนมัติของแต่ละลิงก์",
    "ลิงก์ที่ผู้เข้าร่วมเพิ่มลงในคอลเลกชันและได้รับการยืนยันแล้วจะยังคงอยู่แม้ผู้เข้าร่วมออกหรือถูกนำออก และจะหายจากคอลเลกชันหากผู้เข้าร่วมลบลิงก์นั้นหรือลบบัญชี",
    "คุณบล็อกผู้ใช้อื่นได้ และยกเลิกได้ที่ “ผู้ใช้ที่บล็อก” ในการตั้งค่า เมื่อบล็อก ลิงก์ที่แต่ละฝ่ายเพิ่มจะถูกซ่อนจากอีกฝ่ายในคอลเลกชันที่ใช้ร่วมกัน การโต้ตอบ เช่น คำขอเป็นเพื่อน คำเชิญ คำขอและการอนุมัติการเข้าร่วม จะถูกจำกัด และคุณจะไม่เห็นความคิดเห็นและการแสดงความรู้สึกของผู้ที่ถูกบล็อก",
    "หากคุณบล็อกเจ้าของคอลเลกชันที่คุณเข้าร่วมอยู่ คุณจะออกจากคอลเลกชันนั้น และการยกเลิกการบล็อกจะไม่เพิ่มคุณกลับเข้าไป การบล็อกผู้เข้าร่วมคอลเลกชันของคุณไม่ได้นำเขาออก",
    "การบล็อกไม่ได้ลบลิงก์หรือความคิดเห็น และไม่มีผลกับลิงก์สาธารณะที่ดูโดยไม่เข้าสู่ระบบ",
    "รายงานที่ได้รับจะได้รับการตรวจสอบโดยเจ้าหน้าที่ของ Juple และจะไม่แจ้งข้อมูลของผู้รายงานให้ผู้ถูกรายงานทราบ เมื่อดำเนินการแล้ว เราอาจแจ้งว่าได้ตรวจสอบรายงานแล้ว แต่จะไม่เปิดเผยมาตรการที่ใช้กับอีกฝ่าย",
    "แม้จะลบบัญชีแล้วสมัครใหม่ การทดลองใช้ฟรีจะไม่เริ่มต้นใหม่ และคุณจะใช้ได้เฉพาะเวลาที่เหลือของระยะเวลาทดลองใช้ที่ได้รับในครั้งแรกเท่านั้น เพื่อการนี้ Juple จะเก็บค่าที่สร้างจากตัวระบุบัญชีสำหรับเข้าสู่ระบบ (รวมถึงอีเมลสำหรับการเข้าสู่ระบบด้วยอีเมลแบบเดิม) ซึ่งไม่สามารถแปลงกลับเป็นค่าเดิมได้ พร้อมกับระยะเวลาทดลองใช้ เป็นเวลา 24 เดือนหลังจากการทดลองใช้สิ้นสุด (นโยบายความเป็นส่วนตัว)",
    "ส่งคำเตือน นำลิงก์ที่เกี่ยวข้องออกจากคอลเลกชัน หรือลบคอลเลกชัน",
    "การจำกัดบัญชี: ยังเข้าสู่ระบบ ดูเนื้อหา อ่านประกาศ ส่งออกและลบข้อมูล ลบบัญชี ติดต่อ รายงาน และบล็อกได้ ส่วนการเปลี่ยนแปลงอื่นถูกจำกัด",
    "หากไม่เห็นด้วยกับมาตรการ คุณติดต่อศูนย์ช่วยเหลือได้",
    "ข้อกำหนดนี้มีผลบังคับใช้ตั้งแต่วันที่ {E}",
    "ข้อกำหนดฉบับก่อน (แก้ไขเมื่อวันที่ 27 พฤศจิกายน และ 25 ตุลาคม 2026) และต้นฉบับการให้ความยินยอม (วันที่ 14 ตุลาคม 2026) ยังคงเปิดอ่านได้ในหน้านี้",
]
NEW["id"] = [
    "Ketentuan ini menjelaskan syarat penggunaan aplikasi Juple dan web (layanan web dengan login dan halaman tautan yang dibagikan). Dengan menggunakan layanan, Anda dianggap menyetujui Ketentuan ini.",
    "Akun dibuat dengan masuk menggunakan akun Google atau Apple.",
    "Versi aplikasi sebelumnya masih dapat memakai cara masuk lama melalui Microsoft Entra External ID (seperti email dan kata sandi); kami akan memberi tahu sebelum cara itu diakhiri.",
    "Keamanan akun yang Anda pakai untuk masuk (akun Google atau Apple, atau email dan kata sandi cara lama) menjadi tanggung jawab Anda. Cara masuk yang berbeda adalah akun Juple yang berbeda, meskipun alamat emailnya sama.",
    "Pemilik koleksi menentukan undangan, persetujuan keikutsertaan, pengaturan koleksi publik, kata sandi, dan izin peserta (hanya baca / tambah setelah disetujui / tambah tautan).",
    "Koleksi memiliki tautan pribadi sejak dibuat. Penerima tautan pribadi dapat meminta bergabung dan baru bergabung setelah pemilik menyetujui. Jika koleksi publik diaktifkan, siapa pun yang mengetahui tautan dapat melihat nama koleksi serta judul, alamat, dan pratinjau otomatis setiap tautan.",
    "Tautan yang ditambahkan peserta ke koleksi dan sudah dikonfirmasi tetap ada meskipun peserta tersebut keluar atau dikeluarkan. Tautan itu hilang dari koleksi jika peserta menghapus tautan tersebut atau akunnya.",
    "Anda dapat memblokir pengguna lain dan membuka blokir di “Pengguna yang diblokir” pada pengaturan. Saat memblokir, tautan yang ditambahkan masing-masing pihak disembunyikan dari pihak lain di koleksi bersama, interaksi seperti permintaan pertemanan, undangan, serta permintaan dan persetujuan bergabung dibatasi, dan komentar serta reaksi orang yang diblokir tidak ditampilkan kepada Anda.",
    "Jika Anda memblokir pemilik koleksi yang Anda ikuti, Anda keluar dari koleksi itu, dan membuka blokir tidak menambahkan Anda kembali. Memblokir peserta koleksi Anda sendiri tidak mengeluarkannya.",
    "Pemblokiran tidak menghapus tautan maupun komentar. Pemblokiran tidak berlaku untuk tautan publik yang dilihat tanpa login.",
    "Laporan yang diterima ditinjau oleh petugas Juple, dan informasi pelapor tidak diberitahukan kepada pihak yang dilaporkan. Setelah ditangani, kami dapat memberi tahu bahwa laporan telah ditinjau; kami tidak mengungkapkan tindakan yang diambil terhadap pihak lain.",
    "Jika Anda menghapus akun lalu mendaftar lagi, uji coba gratis tidak dimulai ulang; Anda hanya dapat menggunakan sisa waktu dari periode uji coba yang pertama kali diterima. Untuk keperluan ini, Juple menyimpan nilai yang dibuat dari pengenal akun masuk (termasuk alamat email untuk cara masuk email lama), yang tidak dapat dikembalikan ke nilai aslinya, beserta periode uji coba, selama 24 bulan setelah uji coba berakhir (Kebijakan Privasi).",
    "Pengiriman peringatan, penghapusan tautan terkait dari koleksi, atau penghapusan koleksi",
    "Pembatasan akun: Anda tetap dapat masuk, melihat konten, membaca pemberitahuan, mengekspor dan menghapus data, menghapus akun, menghubungi kami, melapor, dan memblokir; perubahan lainnya dibatasi.",
    "Jika tidak setuju dengan suatu tindakan, Anda dapat menghubungi Pusat Bantuan.",
    "Ketentuan ini berlaku sejak {E}.",
    "Ketentuan sebelumnya (revisi 27 November dan 25 Oktober 2026) dan teks asli persetujuan (14 Oktober 2026) tetap dapat dibaca di halaman ini.",
]
NEW["ru"] = [
    "Настоящие Условия описывают условия использования приложения Juple и веб-версии (веб-сервиса со входом и страниц общих ссылок). Используя сервис, вы считаетесь принявшим настоящие Условия.",
    "Учётная запись создаётся при входе с помощью учётной записи Google или Apple.",
    "Прежние версии приложения по-прежнему могут использовать прежний способ входа через Microsoft Entra External ID (например, адрес электронной почты и пароль); мы сообщим до того, как этот способ прекратится.",
    "За безопасность учётной записи, с помощью которой вы входите (Google или Apple, либо почта и пароль прежнего способа), отвечаете вы. Разные способы входа — это разные учётные записи Juple, даже при одном адресе электронной почты.",
    "Владелец коллекции определяет приглашения, одобрение участия, настройку общедоступной коллекции, пароль и права участников (только чтение / добавление после одобрения / добавление ссылок).",
    "У коллекции с момента создания есть приватная ссылка. Получивший приватную ссылку может запросить участие и присоединяется только после одобрения владельца. Если общедоступная коллекция включена, любой, кто знает ссылку, видит название коллекции, а также заголовок, адрес и автоматический предпросмотр каждой ссылки.",
    "Ссылки, которые участник добавил в коллекцию и которые подтверждены, остаются после его выхода или удаления из коллекции. Они исчезают из коллекции, если участник удалит эти ссылки или свою учётную запись.",
    "Вы можете блокировать других пользователей и снимать блокировку в разделе «Заблокированные пользователи» в настройках. После блокировки добавленные каждым из вас ссылки скрываются от другого в общих коллекциях, ограничиваются такие взаимодействия, как запросы в друзья, приглашения, запросы на участие и их одобрение, а комментарии и реакции заблокированного вам не показываются.",
    "Если вы блокируете владельца коллекции, в которой участвуете, вы выходите из неё, и снятие блокировки не добавляет вас обратно. Блокировка участника вашей коллекции не удаляет его из неё.",
    "Блокировка не удаляет ссылки и комментарии. Она не действует на общедоступные ссылки, открытые без входа.",
    "Полученные жалобы рассматривают сотрудники Juple; сведения о подавшем жалобу не сообщаются тому, на кого она подана. После обработки мы можем сообщить, что жалоба рассмотрена; о принятой в отношении другого лица мере мы не сообщаем.",
    "Если вы удалите учётную запись и зарегистрируетесь снова, бесплатный пробный период не начнётся заново; вы сможете использовать только оставшееся время изначально предоставленного пробного периода. Для этого Juple хранит значение, полученное из идентификатора вашей учётной записи для входа (включая адрес электронной почты при прежнем входе по почте) и не поддающееся обратному преобразованию в исходные значения, вместе с пробным периодом в течение 24 месяцев после его окончания (см. Политику конфиденциальности).",
    "Предупреждение, удаление соответствующей ссылки из коллекции или удаление коллекции",
    "Ограничение учётной записи: можно входить, просматривать, читать уведомления, экспортировать и удалять данные, удалить учётную запись, обращаться к нам, подавать жалобы и блокировать; прочие изменения ограничены.",
    "Если вы не согласны с мерой, вы можете обратиться в Центр поддержки.",
    "Настоящие Условия вступают в силу {E}.",
    "Прежние Условия (редакции от 27 ноября и 25 октября 2026 года) и исходный текст согласия (14 октября 2026 года) по-прежнему доступны для просмотра на этой странице.",
]
NEW["tr"] = [
    "Bu Koşullar, Juple uygulamasının ve web’in (giriş yapılan web hizmeti ile paylaşılan bağlantı sayfalarının) kullanım koşullarını açıklar. Hizmeti kullandığınızda bu Koşulları kabul etmiş sayılırsınız.",
    "Hesap, Google veya Apple hesabıyla giriş yapılarak oluşturulur.",
    "Uygulamanın önceki sürümleri, Microsoft Entra External ID üzerinden eski giriş yöntemini (ör. e-posta ve parola) kullanmaya devam edebilir; bu yöntem sona ermeden önce duyuracağız.",
    "Giriş yaptığınız hesabın (Google veya Apple hesabı ya da eski yöntemdeki e-posta hesabı ve parola) güvenliğinden siz sorumlusunuz. Farklı giriş yöntemleri, e-posta adresi aynı olsa bile farklı Juple hesaplarıdır.",
    "Koleksiyon sahibi davetleri, katılım onayını, herkese açık koleksiyon ayarını, parolayı ve katılımcı izinlerini (yalnızca okuma / onaydan sonra ekleme / bağlantı ekleme) belirler.",
    "Koleksiyonun oluşturulduğu andan itibaren özel bir bağlantısı vardır. Özel bağlantıyı alan kişi katılmak isteyebilir ve yalnızca sahip onayladığında katılır. Herkese açık koleksiyon açıkken bağlantıyı bilen herkes koleksiyonun adını ve her bağlantının başlığını, adresini ve otomatik önizlemesini görebilir.",
    "Bir katılımcının koleksiyona eklediği ve onaylanan bağlantılar, katılımcı ayrılsa veya çıkarılsa da kalır. Katılımcı bu bağlantıları veya hesabını silerse koleksiyondan da kaybolur.",
    "Diğer kullanıcıları engelleyebilir ve engeli ayarlardaki “Engellenen kullanıcılar” bölümünden kaldırabilirsiniz. Engellediğinizde, ortak koleksiyonlarda her birinizin eklediği bağlantılar diğerinden gizlenir; arkadaşlık istekleri, davetler, katılım istekleri ve onayları gibi etkileşimler kısıtlanır ve engellediğiniz kişinin yorum ve tepkileri size gösterilmez.",
    "Katıldığınız bir koleksiyonun sahibini engellerseniz o koleksiyondan ayrılırsınız; engeli kaldırmak sizi yeniden eklemez. Kendi koleksiyonunuzdaki bir katılımcıyı engellemek onu koleksiyondan çıkarmaz.",
    "Engelleme bağlantıları veya yorumları silmez. Giriş yapmadan görüntülenen herkese açık bağlantılara uygulanmaz.",
    "Alınan şikâyetler Juple yetkilileri tarafından incelenir ve şikâyet edenin bilgileri şikâyet edilen kişiye bildirilmez. İşlem tamamlandığında şikâyetin incelendiğini bildirebiliriz; diğer kişiye uygulanan önlemi açıklamayız.",
    "Hesabınızı silip yeniden kaydolsanız da ücretsiz deneme yeniden başlamaz; yalnızca ilk aldığınız deneme süresinden kalan süreyi kullanabilirsiniz. Bu amaçla Juple, giriş hesabı tanımlayıcınızdan (eski e-posta girişinde e-posta adresi dahil) üretilen, özgün değerlere geri dönüştürülemeyen bir değeri deneme süresiyle birlikte denemenin bitiminden sonra 24 ay boyunca saklar (Gizlilik Politikası).",
    "Uyarı gönderilmesi, ilgili bağlantının koleksiyondan kaldırılması veya koleksiyonun silinmesi",
    "Hesap kısıtlaması: giriş yapabilir, içeriği görüntüleyebilir, bildirimleri okuyabilir, verilerinizi dışa aktarıp silebilir, hesabınızı silebilir, bize ulaşabilir, şikâyet edebilir ve engelleyebilirsiniz; diğer değişiklikler kısıtlanır.",
    "Bir önleme itiraz etmek isterseniz Müşteri Merkezi’ne başvurabilirsiniz.",
    "Bu Koşullar {E} tarihinde yürürlüğe girer.",
    "Önceki Koşullar (27 Kasım ve 25 Ekim 2026 tarihli revizyonlar) ve özgün onay metni (14 Ekim 2026) bu sayfada okunabilmeye devam eder.",
]
NEW["ar"] = [
    "توضح هذه الشروط شروط استخدام تطبيق Juple والويب (خدمة الويب بتسجيل الدخول وصفحات الروابط المشتركة). باستخدامك الخدمة، تُعدّ موافقًا على هذه الشروط.",
    "يُنشأ الحساب بتسجيل الدخول بحساب Google أو Apple.",
    "لا تزال الإصدارات السابقة من التطبيق قادرة على استخدام طريقة الدخول السابقة عبر Microsoft Entra External ID (مثل البريد الإلكتروني وكلمة المرور)، وسنعلن ذلك قبل إنهاء هذه الطريقة.",
    "أنت مسؤول عن أمان الحساب الذي تسجل به الدخول (حساب Google أو Apple، أو بريدك وكلمة المرور في الطريقة السابقة). طرق الدخول المختلفة تمثل حسابات Juple مختلفة حتى لو كان البريد الإلكتروني نفسه.",
    "يحدد مالك المجموعة الدعوات، والموافقة على الانضمام، وإعداد المجموعة العامة، وكلمة المرور، وصلاحيات المشاركين (للقراءة فقط / الإضافة بعد الموافقة / إضافة الروابط).",
    "للمجموعة رابط خاص منذ إنشائها. يمكن لمن يتلقى الرابط الخاص طلب الانضمام، ولا ينضم إلا بموافقة المالك. وعند تفعيل المجموعة العامة، يمكن لكل من يعرف الرابط رؤية اسم المجموعة وعنوان كل رابط وعنوانه الإلكتروني ومعاينته التلقائية.",
    "الروابط التي أضافها مشارك إلى مجموعة وتم تأكيدها تبقى بعد مغادرته أو إزالته. وتختفي من المجموعة إذا حذف المشارك تلك الروابط أو حسابه.",
    "يمكنك حظر مستخدمين آخرين وإلغاء الحظر من «المستخدمون المحظورون» في الإعدادات. عند الحظر تُخفى الروابط التي أضافها كل منكما عن الآخر في المجموعات المشتركة، وتُقيَّد تفاعلات مثل طلبات الصداقة والدعوات وطلبات الانضمام والموافقة عليها، ولا تظهر لك تعليقات المحظور وتفاعلاته.",
    "إذا حظرت مالك مجموعة تشارك فيها، فستغادرها، ولا يعيدك إلغاء الحظر إليها. وحظر مشارك في مجموعتك لا يزيله منها.",
    "لا يحذف الحظر الروابط أو التعليقات، ولا ينطبق على الروابط العامة التي تُعرض دون تسجيل الدخول.",
    "يراجع موظفو Juple البلاغات الواردة، ولا تُكشف معلومات المُبلِّغ للشخص المُبلَّغ عنه. وبعد معالجة البلاغ قد نخبرك بأنه تمت مراجعته، ولا نكشف الإجراء المتخذ بحق الطرف الآخر.",
    "إذا حذفت حسابك ثم سجّلت من جديد، لا تبدأ التجربة المجانية من جديد، ولا يمكنك سوى استخدام الوقت المتبقي من فترة التجربة التي حصلت عليها أول مرة. ولهذا الغرض، يحتفظ Juple بقيمة مُنشأة من معرّف حساب تسجيل الدخول (ويشمل البريد الإلكتروني في طريقة الدخول السابقة بالبريد) لا يمكن إعادتها إلى القيم الأصلية، مع فترة التجربة، لمدة 24 شهرًا بعد انتهاء التجربة (سياسة الخصوصية).",
    "إرسال تحذير، أو إزالة الرابط المعني من مجموعة، أو حذف مجموعة",
    "تقييد الحساب: يمكنك تسجيل الدخول والعرض وقراءة الإشعارات وتصدير بياناتك وحذفها وحذف حسابك والتواصل معنا والإبلاغ والحظر، وتُقيَّد التغييرات الأخرى.",
    "إذا كنت تعترض على إجراء، يمكنك التواصل مع مركز العملاء.",
    "تسري هذه الشروط اعتبارًا من {E}.",
    "لا تزال الشروط السابقة (المعدّلة في 27 نوفمبر و25 أكتوبر 2026) ونص الموافقة الأصلي (14 أكتوبر 2026) متاحة للاطلاع على هذه الصفحة.",
]
NEW["hi"] = [
    "ये शर्तें Juple ऐप और वेब (साइन इन वाली वेब सेवा और साझा लिंक के पेज) के उपयोग की शर्तें बताती हैं। सेवा का उपयोग करने पर माना जाता है कि आप इन शर्तों का पालन करने के लिए सहमत हैं।",
    "खाता Google या Apple खाते से साइन इन करके बनाया जाता है।",
    "ऐप के पुराने संस्करण Microsoft Entra External ID वाला पुराना साइन-इन तरीका (जैसे ईमेल और पासवर्ड) अभी इस्तेमाल कर सकते हैं; इस तरीके को बंद करने से पहले हम सूचना देंगे।",
    "जिस खाते से आप साइन इन करते हैं (Google या Apple खाता, या पुराने तरीके का ईमेल और पासवर्ड), उसकी सुरक्षा आपकी ज़िम्मेदारी है। अलग-अलग साइन-इन तरीके अलग-अलग Juple खाते हैं, भले ही ईमेल पता एक हो।",
    "संग्रह का स्वामी आमंत्रण, भागीदारी की स्वीकृति, सार्वजनिक संग्रह सेटिंग, पासवर्ड और प्रतिभागियों की अनुमतियाँ (केवल पढ़ना / स्वीकृति के बाद जोड़ना / लिंक जोड़ना) तय करता है।",
    "संग्रह बनते ही उसका एक निजी लिंक होता है। निजी लिंक पाने वाला व्यक्ति जुड़ने का अनुरोध कर सकता है और स्वामी की स्वीकृति पर ही जुड़ता है। सार्वजनिक संग्रह चालू होने पर लिंक जानने वाला कोई भी संग्रह का नाम और हर लिंक का शीर्षक, पता और स्वचालित पूर्वावलोकन देख सकता है।",
    "प्रतिभागी द्वारा संग्रह में जोड़े गए और पुष्टि हो चुके लिंक उसके छोड़ने या हटाए जाने के बाद भी बने रहते हैं। यदि प्रतिभागी वे लिंक या अपना खाता हटाता है, तो वे संग्रह से भी हट जाते हैं।",
    "आप अन्य उपयोगकर्ताओं को ब्लॉक कर सकते हैं और सेटिंग में “ब्लॉक किए गए उपयोगकर्ता” से अनब्लॉक कर सकते हैं। ब्लॉक करने पर साझा संग्रहों में आप दोनों के जोड़े लिंक एक-दूसरे से छिप जाते हैं, मित्र अनुरोध, आमंत्रण, जुड़ने के अनुरोध और स्वीकृति जैसी बातचीत सीमित होती है, और ब्लॉक किए गए व्यक्ति की टिप्पणियाँ व प्रतिक्रियाएँ आपको नहीं दिखतीं।",
    "जिस संग्रह में आप शामिल हैं उसके स्वामी को ब्लॉक करने पर आप उस संग्रह से बाहर हो जाते हैं, और अनब्लॉक करने से आप वापस नहीं जुड़ते। अपने संग्रह के प्रतिभागी को ब्लॉक करने से वह हटता नहीं है।",
    "ब्लॉक करने से लिंक या टिप्पणियाँ नहीं हटतीं। बिना साइन इन देखे जाने वाले सार्वजनिक लिंक पर यह लागू नहीं होता।",
    "प्राप्त रिपोर्टों की समीक्षा Juple के कर्मचारी करते हैं, और रिपोर्ट करने वाले की जानकारी रिपोर्ट किए गए व्यक्ति को नहीं बताई जाती। कार्रवाई पूरी होने पर हम बता सकते हैं कि रिपोर्ट की समीक्षा हो गई है; दूसरे व्यक्ति पर क्या कदम उठाया गया, यह नहीं बताते।",
    "खाता हटाकर दोबारा पंजीकरण करने पर निःशुल्क ट्रायल फिर से शुरू नहीं होता; आप केवल पहली बार मिली ट्रायल अवधि का शेष समय ही उपयोग कर सकते हैं। इसके लिए Juple आपके साइन-इन खाते के पहचानकर्ता (पुराने ईमेल साइन-इन में ईमेल पता सहित) से बनाया गया ऐसा मान, जिसे मूल मान में वापस नहीं बदला जा सकता, ट्रायल अवधि के साथ ट्रायल समाप्त होने के बाद 24 महीने तक रखता है (गोपनीयता नीति)।",
    "चेतावनी भेजना, संबंधित लिंक को संग्रह से हटाना, या संग्रह हटाना",
    "खाता प्रतिबंध: आप साइन इन कर सकते हैं, सामग्री देख सकते हैं, सूचनाएँ पढ़ सकते हैं, डेटा निर्यात और हटा सकते हैं, खाता हटा सकते हैं, संपर्क, रिपोर्ट और ब्लॉक कर सकते हैं; अन्य बदलाव सीमित रहते हैं।",
    "किसी कार्रवाई से असहमत होने पर आप ग्राहक केंद्र से संपर्क कर सकते हैं।",
    "ये शर्तें {E} से लागू होती हैं।",
    "पिछली शर्तें (27 नवंबर और 25 अक्तूबर 2026 के संशोधन) और मूल सहमति पाठ (14 अक्तूबर 2026) इस पेज पर पढ़े जा सकते हैं।",
]


def drop_last_sentence(text):
    """Section 1: the last sentence (purchase records) goes. Works on the reviewed translations as they are."""
    parts = [p for p in re.split(r"(?<=[.。।])\s*", text.strip()) if p]
    if len(parts) < 2:  # Thai has no sentence marks: the last clause starts with "การบันทึกการซื้อ"
        head, sep, _ = text.partition(" การบันทึกการซื้อ")
        assert sep, text
        return head
    return ("" if re.search(r"。", text) else " ").join(parts[:-1])


def revise(document, language, version):
    n = dict(zip(KEYS, NEW[language]))
    assert len(NEW[language]) == len(KEYS), language
    out = copy.deepcopy(document)
    out["updated"] = version
    out["intro"] = n["intro"]
    blocks = {section["id"]: section["blocks"] for section in out["sections"]}
    blocks["service"][0]["text"] = drop_last_sentence(blocks["service"][0]["text"])
    accounts = blocks["accounts"][0]["items"]
    accounts[0:1] = [n["a1"], n["a2"], n["a3"]]
    sharing = blocks["sharing"][0]["items"]
    sharing[:] = [n["s1"], n["s2"], sharing[1], n["s3"], sharing[2]]
    reporting = blocks["reporting"][0]["items"]
    reporting[:] = [reporting[0], n["b1"], n["b2"], n["b3"], n["report"]]
    blocks["subscription"][1]["items"][2] = n["ledger"]
    measures = blocks["restriction"][1]["items"]
    measures[:] = [measures[0], n["m1"], n["m2"], measures[4]]
    separator = "" if language in ("ja", "zh-Hans", "zh-Hant") else " "
    blocks["restriction"][2]["text"] += separator + n["appeal"]
    blocks["restriction"].append({"kind": "p", "text": O1[language]})
    addendum = blocks["addendum"][0]["items"]
    addendum[0] = n["effective"].replace("{E}", version)
    addendum[2] = n["previous"]
    return out


def parts(document):
    out = [document["title"], document["intro"]]
    for section in document["sections"]:
        out.append(section["title"])
        for block in section["blocks"]:
            out += [block["text"]] if block["kind"] == "p" else list(block["items"])
    return out


def content_hash(document):
    return hashlib.sha256("\n".join(parts(document)).encode("utf-8")).hexdigest()


def build(version):
    with open(SOURCE, encoding="utf-8") as handle:
        source = json.load(handle)
    assert content_hash(source["document"]) == source["contentHash"] and source["version"] == "2026-11-27", "the published source changed: review again"
    with open(BASE, encoding="utf-8") as handle:
        base = {entry["language"]: entry["document"] for entry in json.load(handle)}
    korean = revise(source["document"], "ko", version)
    result = {key: source[key] for key in ("language", "consentLanguages", "supportedLanguages")}
    result = {"version": version, **result, "contentHash": content_hash(korean), "document": korean, "approvedTranslations": []}
    for language in source["supportedLanguages"]:
        if language == "ko":
            continue
        document = revise(base[language], language, version)
        assert [(s["id"], [len(b.get("items", [1])) for b in s["blocks"]]) for s in document["sections"]] == \
               [(s["id"], [len(b.get("items", [1])) for b in s["blocks"]]) for s in korean["sections"]], language
        result["approvedTranslations"].append({
            "language": language, "version": version, "sourceContentHash": result["contentHash"],
            "contentHash": content_hash(document), "document": document,
            "approval": {"status": "pending", "legalReview": "", "languageReview": ""}})
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True, help="revision date, YYYY-MM-DD")
    parser.add_argument("--out", default=os.path.join(HERE, "preview"))
    args = parser.parse_args()
    assert re.fullmatch(r"20\d\d-\d\d-\d\d", args.version)
    os.makedirs(args.out, exist_ok=True)
    package = build(args.version)
    with open(os.path.join(args.out, "PublishedTerms.candidate.json"), "w", encoding="utf-8", newline="\n") as handle:
        json.dump(package, handle, ensure_ascii=False, indent=1)
        handle.write("\n")
    print(args.version, "ko", package["contentHash"][:12], "translations", len(package["approvedTranslations"]))
