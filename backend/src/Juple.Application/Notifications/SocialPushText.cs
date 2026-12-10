using System.Globalization;
using Juple.Domain.Notifications;

namespace Juple.Application.Notifications;

/// <summary>
/// Title/body of the visible social Push notifications, in the device registration's own locale
/// (PushDeviceRegistration.Locale - the app language the user picked, see the Mobile registration
/// sync). Covers every app language; an unknown locale falls back to its base language, then English.
/// The only inserted values are the sender's display name (or Juple ID), the Collection name
/// (shortened to CollectionNameMaxLength) and a link count - never a private friend note, a link's
/// URL/memo or anything else.
/// </summary>
public static class SocialPushText
{
    /// <summary>Longer Collection names end in "…" - the push body must stay readable on a lock screen.</summary>
    public const int CollectionNameMaxLength = 40;

    private sealed record Texts(string FriendTitle, string FriendBody, string InviteTitle, string InviteBody);

    /// <summary>
    /// CollectionItemsAdded: {0} = who added (By only), {1} = Collection name, {2} = link count (Many only).
    /// Public = added through the Collection's public link - who added it is never named.
    /// </summary>
    private sealed record ItemTexts(string Title, string By, string One, string Many, string Public);

    private static readonly Dictionary<string, ItemTexts> ItemsByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("새 링크", "{0}님이 '{1}'에 새 링크를 추가했어요.", "'{1}' 컬렉션에 새 링크가 추가됐어요.", "'{1}'에 링크 {2}개가 추가됐어요.", "'{1}'에 공개 링크를 통해 새 링크가 추가됐어요."),
        ["en"] = new("New link", "{0} added a new link to \"{1}\".", "A new link was added to the collection \"{1}\".", "{2} links were added to \"{1}\".", "A new link was added to \"{1}\" through its public link."),
        ["ja"] = new("新しいリンク", "{0}さんが「{1}」に新しいリンクを追加しました。", "コレクション「{1}」に新しいリンクが追加されました。", "「{1}」にリンクが{2}件追加されました。", "公開リンクから「{1}」に新しいリンクが追加されました。"),
        ["zh-Hans"] = new("新链接", "{0} 向「{1}」添加了新链接。", "合集「{1}」中添加了新链接。", "「{1}」中添加了 {2} 个链接。", "有人通过公开链接向「{1}」添加了新链接。"),
        ["zh-Hant"] = new("新連結", "{0} 在「{1}」新增了連結。", "合集「{1}」新增了連結。", "「{1}」新增了 {2} 個連結。", "有人透過公開連結在「{1}」新增了連結。"),
        ["es"] = new("Nuevo enlace", "{0} añadió un nuevo enlace a «{1}».", "Se añadió un nuevo enlace a la colección «{1}».", "Se añadieron {2} enlaces a «{1}».", "Se añadió un nuevo enlace a «{1}» a través de su enlace público."),
        ["fr"] = new("Nouveau lien", "{0} a ajouté un nouveau lien à « {1} ».", "Un nouveau lien a été ajouté à la collection « {1} ».", "{2} liens ont été ajoutés à « {1} ».", "Un nouveau lien a été ajouté à « {1} » via son lien public."),
        ["de"] = new("Neuer Link", "{0} hat „{1}“ einen neuen Link hinzugefügt.", "Der Sammlung „{1}“ wurde ein neuer Link hinzugefügt.", "„{1}“ wurden {2} Links hinzugefügt.", "„{1}“ wurde über den öffentlichen Link ein neuer Link hinzugefügt."),
        ["it"] = new("Nuovo link", "{0} ha aggiunto un nuovo link a «{1}».", "È stato aggiunto un nuovo link alla raccolta «{1}».", "Sono stati aggiunti {2} link a «{1}».", "È stato aggiunto un nuovo link a «{1}» tramite il link pubblico."),
        ["pt-BR"] = new("Novo link", "{0} adicionou um novo link a \"{1}\".", "Um novo link foi adicionado à coleção \"{1}\".", "{2} links foram adicionados a \"{1}\".", "Um novo link foi adicionado a \"{1}\" pelo link público."),
        ["vi"] = new("Liên kết mới", "{0} đã thêm một liên kết mới vào \"{1}\".", "Một liên kết mới đã được thêm vào bộ sưu tập \"{1}\".", "Đã thêm {2} liên kết vào \"{1}\".", "Một liên kết mới đã được thêm vào \"{1}\" qua liên kết công khai."),
        ["th"] = new("ลิงก์ใหม่", "{0} เพิ่มลิงก์ใหม่ใน \"{1}\"", "มีการเพิ่มลิงก์ใหม่ในคอลเลกชัน \"{1}\"", "มีการเพิ่มลิงก์ {2} รายการใน \"{1}\"", "มีการเพิ่มลิงก์ใหม่ใน \"{1}\" ผ่านลิงก์สาธารณะ"),
        ["id"] = new("Tautan baru", "{0} menambahkan tautan baru ke \"{1}\".", "Tautan baru ditambahkan ke koleksi \"{1}\".", "{2} tautan ditambahkan ke \"{1}\".", "Tautan baru ditambahkan ke \"{1}\" melalui tautan publik."),
        ["ru"] = new("Новая ссылка", "{0} добавляет новую ссылку в «{1}».", "В коллекцию «{1}» добавлена новая ссылка.", "В «{1}» добавлено ссылок: {2}.", "В «{1}» добавлена новая ссылка через публичную ссылку."),
        ["tr"] = new("Yeni bağlantı", "{0}, \"{1}\" koleksiyonuna yeni bir bağlantı ekledi.", "\"{1}\" koleksiyonuna yeni bir bağlantı eklendi.", "\"{1}\" koleksiyonuna {2} bağlantı eklendi.", "\"{1}\" koleksiyonuna herkese açık bağlantı üzerinden yeni bir bağlantı eklendi."),
        ["ar"] = new("رابط جديد", "أضاف {0} رابطًا جديدًا إلى \"{1}\".", "تمت إضافة رابط جديد إلى المجموعة \"{1}\".", "عدد الروابط المضافة إلى \"{1}\": {2}.", "تمت إضافة رابط جديد إلى \"{1}\" عبر الرابط العام."),
        ["hi"] = new("नया लिंक", "{0} ने \"{1}\" में नया लिंक जोड़ा है।", "\"{1}\" संग्रह में नया लिंक जोड़ा गया है।", "\"{1}\" में {2} लिंक जोड़े गए हैं।", "सार्वजनिक लिंक के ज़रिए \"{1}\" में नया लिंक जोड़ा गया है।"),
    };

    /// <summary>CollectionLinkShared: {0} = who passed the link on, {1} = Collection name.</summary>
    private sealed record LinkTexts(string Title, string Body);

    private static readonly Dictionary<string, LinkTexts> LinkByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("컬렉션 링크", "{0}님이 '{1}' 컬렉션 링크를 보냈어요."),
        ["en"] = new("Collection link", "{0} sent you a link to the collection \"{1}\"."),
        ["ja"] = new("コレクションのリンク", "{0}さんからコレクション「{1}」のリンクが届きました。"),
        ["zh-Hans"] = new("合集链接", "{0} 向你发送了合集「{1}」的链接。"),
        ["zh-Hant"] = new("合集連結", "{0} 傳送了合集「{1}」的連結給你。"),
        ["es"] = new("Enlace de colección", "{0} te envió el enlace de la colección «{1}»."),
        ["fr"] = new("Lien de collection", "{0} vous a envoyé le lien de la collection « {1} »."),
        ["de"] = new("Link zur Sammlung", "{0} hat dir den Link zur Sammlung „{1}“ gesendet."),
        ["it"] = new("Link della raccolta", "{0} ti ha inviato il link della raccolta «{1}»."),
        ["pt-BR"] = new("Link da coleção", "{0} enviou para você o link da coleção \"{1}\"."),
        ["vi"] = new("Liên kết bộ sưu tập", "{0} đã gửi cho bạn liên kết bộ sưu tập \"{1}\"."),
        ["th"] = new("ลิงก์คอลเลกชัน", "{0} ส่งลิงก์คอลเลกชัน \"{1}\" ให้คุณ"),
        ["id"] = new("Tautan koleksi", "{0} mengirimi Anda tautan koleksi \"{1}\"."),
        ["ru"] = new("Ссылка на коллекцию", "{0} отправляет вам ссылку на коллекцию «{1}»."),
        ["tr"] = new("Koleksiyon bağlantısı", "{0} size \"{1}\" koleksiyonunun bağlantısını gönderdi."),
        ["ar"] = new("رابط مجموعة", "أرسل إليك {0} رابط المجموعة \"{1}\"."),
        ["hi"] = new("संग्रह का लिंक", "{0} ने आपको \"{1}\" संग्रह का लिंक भेजा है।"),
    };

    /// <summary>
    /// Types 8-12: {0} = who reacted/commented (reaction and comment only), {1} = Collection name. A
    /// proposal and its result never name anyone, and nothing says which reaction or what a comment said.
    /// </summary>
    private sealed record CollaborationTexts(
        string ReactionTitle, string ReactionBody,
        string CommentTitle, string CommentBody,
        string SubmissionTitle, string SubmissionBody,
        string ApprovedTitle, string ApprovedBody,
        string RejectedTitle, string RejectedBody);

    /// <summary>Types 15 and 16: {0} = who replied / hearted. Nothing says what the comment or the reply said.</summary>
    private sealed record ThreadTexts(string ReplyTitle, string ReplyBody, string LikeTitle, string LikeBody);

    private static readonly Dictionary<string, ThreadTexts> ThreadByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("새 답글", "{0}님이 회원님의 댓글에 답글을 남겼어요.", "댓글 좋아요", "{0}님이 회원님의 댓글을 좋아합니다."),
        ["en"] = new("New reply", "{0} replied to your comment.", "Comment liked", "{0} liked your comment."),
        ["ja"] = new("新しい返信", "{0}さんがあなたのコメントに返信しました。", "コメントにいいね", "{0}さんがあなたのコメントにいいねしました。"),
        ["zh-Hans"] = new("新回复", "{0} 回复了你的评论。", "评论获赞", "{0} 赞了你的评论。"),
        ["zh-Hant"] = new("新回覆", "{0} 回覆了你的留言。", "留言獲讚", "{0} 說你的留言讚。"),
        ["es"] = new("Nueva respuesta", "{0} respondió a tu comentario.", "Comentario con me gusta", "A {0} le gustó tu comentario."),
        ["fr"] = new("Nouvelle réponse", "{0} a répondu à votre commentaire.", "Commentaire aimé", "{0} a aimé votre commentaire."),
        ["de"] = new("Neue Antwort", "{0} hat auf deinen Kommentar geantwortet.", "Kommentar gefällt", "{0} gefällt dein Kommentar."),
        ["it"] = new("Nuova risposta", "{0} ha risposto al tuo commento.", "Commento apprezzato", "A {0} è piaciuto il tuo commento."),
        ["pt-BR"] = new("Nova resposta", "{0} respondeu ao seu comentário.", "Comentário curtido", "{0} curtiu o seu comentário."),
        ["vi"] = new("Phản hồi mới", "{0} đã phản hồi bình luận của bạn.", "Bình luận được thích", "{0} đã thích bình luận của bạn."),
        ["th"] = new("การตอบกลับใหม่", "{0} ตอบกลับความคิดเห็นของคุณ", "ความคิดเห็นถูกใจ", "{0} ถูกใจความคิดเห็นของคุณ"),
        ["id"] = new("Balasan baru", "{0} membalas komentar Anda.", "Komentar disukai", "{0} menyukai komentar Anda."),
        ["ru"] = new("Новый ответ", "{0} ответил(а) на ваш комментарий.", "Комментарию поставили лайк", "{0} оценил(а) ваш комментарий."),
        ["tr"] = new("Yeni yanıt", "{0} yorumunuza yanıt verdi.", "Yorum beğenildi", "{0} yorumunuzu beğendi."),
        ["ar"] = new("رد جديد", "ردّ {0} على تعليقك.", "إعجاب بتعليق", "أُعجب {0} بتعليقك."),
        ["hi"] = new("नया जवाब", "{0} ने आपकी टिप्पणी का जवाब दिया।", "टिप्पणी पसंद की गई", "{0} को आपकी टिप्पणी पसंद आई।"),
    };

    /// <summary>Types 17-19: {0} = who asked, {1} = the Collection. The result texts never name the Owner.</summary>
    private sealed record JoinTexts(string RequestTitle, string RequestBody, string ApprovedTitle, string ApprovedBody, string RejectedTitle, string RejectedBody);

    private static readonly Dictionary<string, JoinTexts> JoinByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("참여 요청", "{0}님이 '{1}' 컬렉션에 참여를 요청했어요.", "참가 승인", "'{1}'에 참가할 수 있게 됐어요.", "참가 미승인", "'{1}' 참가 요청이 승인되지 않았어요."),
        ["en"] = new("Join request", "{0} asked to join '{1}'.", "Request approved", "You can now join '{1}'.", "Request declined", "Your request to join '{1}' was not approved."),
        ["ja"] = new("参加リクエスト", "{0}さんが'{1}'への参加をリクエストしました。", "参加が承認されました", "'{1}'に参加できるようになりました。", "参加が承認されませんでした", "'{1}'への参加リクエストは承認されませんでした。"),
        ["zh-Hans"] = new("加入请求", "{0} 请求加入“{1}”。", "加入已获批准", "你现在可以加入“{1}”了。", "加入未获批准", "你加入“{1}”的请求未获批准。"),
        ["zh-Hant"] = new("加入請求", "{0} 請求加入「{1}」。", "加入已獲批准", "你現在可以加入「{1}」了。", "加入未獲批准", "你加入「{1}」的請求未獲批准。"),
        ["es"] = new("Solicitud de unión", "{0} pidió unirse a «{1}».", "Solicitud aprobada", "Ya puedes unirte a «{1}».", "Solicitud rechazada", "Tu solicitud para unirte a «{1}» no fue aprobada."),
        ["fr"] = new("Demande de participation", "{0} a demandé à rejoindre « {1} ».", "Demande approuvée", "Vous pouvez maintenant rejoindre « {1} ».", "Demande refusée", "Votre demande pour rejoindre « {1} » n'a pas été approuvée."),
        ["de"] = new("Beitrittsanfrage", "{0} möchte „{1}“ beitreten.", "Anfrage genehmigt", "Du kannst „{1}“ jetzt beitreten.", "Anfrage abgelehnt", "Deine Anfrage für „{1}“ wurde nicht genehmigt."),
        ["it"] = new("Richiesta di partecipazione", "{0} ha chiesto di unirsi a «{1}».", "Richiesta approvata", "Ora puoi unirti a «{1}».", "Richiesta rifiutata", "La tua richiesta per «{1}» non è stata approvata."),
        ["pt-BR"] = new("Pedido para participar", "{0} pediu para participar de \"{1}\".", "Pedido aprovado", "Agora você pode participar de \"{1}\".", "Pedido recusado", "Seu pedido para participar de \"{1}\" não foi aprovado."),
        ["vi"] = new("Yêu cầu tham gia", "{0} muốn tham gia \"{1}\".", "Yêu cầu được duyệt", "Bây giờ bạn có thể tham gia \"{1}\".", "Yêu cầu bị từ chối", "Yêu cầu tham gia \"{1}\" của bạn không được duyệt."),
        ["th"] = new("คำขอเข้าร่วม", "{0} ขอเข้าร่วม \"{1}\"", "อนุมัติคำขอแล้ว", "ตอนนี้คุณเข้าร่วม \"{1}\" ได้แล้ว", "คำขอไม่ได้รับอนุมัติ", "คำขอเข้าร่วม \"{1}\" ของคุณไม่ได้รับอนุมัติ"),
        ["id"] = new("Permintaan bergabung", "{0} meminta bergabung ke \"{1}\".", "Permintaan disetujui", "Sekarang Anda dapat bergabung ke \"{1}\".", "Permintaan ditolak", "Permintaan Anda untuk bergabung ke \"{1}\" tidak disetujui."),
        ["ru"] = new("Запрос на вступление", "{0} просит вступить в «{1}».", "Запрос одобрен", "Теперь вы можете вступить в «{1}».", "Запрос отклонён", "Ваш запрос на вступление в «{1}» не одобрен."),
        ["tr"] = new("Katılma isteği", "{0}, \"{1}\" koleksiyonuna katılmak istiyor.", "İstek onaylandı", "Artık \"{1}\" koleksiyonuna katılabilirsiniz.", "İstek reddedildi", "\"{1}\" koleksiyonuna katılma isteğiniz onaylanmadı."),
        ["ar"] = new("طلب انضمام", "طلب {0} الانضمام إلى «{1}».", "تمت الموافقة على الطلب", "يمكنك الآن الانضمام إلى «{1}».", "تم رفض الطلب", "لم تتم الموافقة على طلبك للانضمام إلى «{1}»."),
        ["hi"] = new("जुड़ने का अनुरोध", "{0} ने \"{1}\" से जुड़ने का अनुरोध किया है।", "अनुरोध स्वीकृत", "अब आप \"{1}\" से जुड़ सकते हैं।", "अनुरोध अस्वीकृत", "\"{1}\" से जुड़ने का आपका अनुरोध स्वीकृत नहीं हुआ।"),
    };

    private static readonly Dictionary<string, CollaborationTexts> CollaborationByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new(
            "새 반응", "{0}님이 '{1}'에 있는 내 링크에 반응을 남겼어요.",
            "새 댓글", "{0}님이 '{1}'에 있는 내 링크에 댓글을 남겼어요.",
            "승인 요청", "'{1}'에 승인을 기다리는 새 링크가 있어요.",
            "링크 승인", "'{1}'에 보낸 링크가 승인됐어요.",
            "링크 미승인", "'{1}'에 보낸 링크가 승인되지 않았어요."),
        ["en"] = new(
            "New reaction", "{0} reacted to your link in \"{1}\".",
            "New comment", "{0} commented on your link in \"{1}\".",
            "Approval request", "A new link is waiting for your approval in \"{1}\".",
            "Link approved", "The link you sent to \"{1}\" was approved.",
            "Link not approved", "The link you sent to \"{1}\" was not approved."),
        ["ja"] = new(
            "新しいリアクション", "{0}さんが「{1}」のあなたのリンクにリアクションしました。",
            "新しいコメント", "{0}さんが「{1}」のあなたのリンクにコメントしました。",
            "承認リクエスト", "「{1}」に承認待ちの新しいリンクがあります。",
            "リンクが承認されました", "「{1}」に送ったリンクが承認されました。",
            "リンクは承認されませんでした", "「{1}」に送ったリンクは承認されませんでした。"),
        ["zh-Hans"] = new(
            "新回应", "{0} 回应了你在「{1}」中的链接。",
            "新评论", "{0} 评论了你在「{1}」中的链接。",
            "审核请求", "「{1}」中有新链接等待你审核。",
            "链接已通过", "你发送到「{1}」的链接已通过审核。",
            "链接未通过", "你发送到「{1}」的链接未通过审核。"),
        ["zh-Hant"] = new(
            "新回應", "{0} 回應了你在「{1}」中的連結。",
            "新留言", "{0} 在「{1}」中對你的連結留言。",
            "審核請求", "「{1}」中有新連結等待你審核。",
            "連結已通過", "你傳送到「{1}」的連結已通過審核。",
            "連結未通過", "你傳送到「{1}」的連結未通過審核。"),
        ["es"] = new(
            "Nueva reacción", "{0} reaccionó a tu enlace en «{1}».",
            "Nuevo comentario", "{0} comentó tu enlace en «{1}».",
            "Solicitud de aprobación", "Hay un nuevo enlace esperando tu aprobación en «{1}».",
            "Enlace aprobado", "Se aprobó el enlace que enviaste a «{1}».",
            "Enlace no aprobado", "No se aprobó el enlace que enviaste a «{1}»."),
        ["fr"] = new(
            "Nouvelle réaction", "{0} a réagi à votre lien dans « {1} ».",
            "Nouveau commentaire", "{0} a commenté votre lien dans « {1} ».",
            "Demande d’approbation", "Un nouveau lien attend votre approbation dans « {1} ».",
            "Lien approuvé", "Le lien que vous avez envoyé à « {1} » a été approuvé.",
            "Lien non approuvé", "Le lien que vous avez envoyé à « {1} » n’a pas été approuvé."),
        ["de"] = new(
            "Neue Reaktion", "{0} hat auf deinen Link in „{1}“ reagiert.",
            "Neuer Kommentar", "{0} hat deinen Link in „{1}“ kommentiert.",
            "Freigabeanfrage", "In „{1}“ wartet ein neuer Link auf deine Freigabe.",
            "Link freigegeben", "Der Link, den du an „{1}“ gesendet hast, wurde freigegeben.",
            "Link nicht freigegeben", "Der Link, den du an „{1}“ gesendet hast, wurde nicht freigegeben."),
        ["it"] = new(
            "Nuova reazione", "{0} ha reagito al tuo link in «{1}».",
            "Nuovo commento", "{0} ha commentato il tuo link in «{1}».",
            "Richiesta di approvazione", "In «{1}» c’è un nuovo link in attesa della tua approvazione.",
            "Link approvato", "Il link che hai inviato a «{1}» è stato approvato.",
            "Link non approvato", "Il link che hai inviato a «{1}» non è stato approvato."),
        ["pt-BR"] = new(
            "Nova reação", "{0} reagiu ao seu link em \"{1}\".",
            "Novo comentário", "{0} comentou no seu link em \"{1}\".",
            "Pedido de aprovação", "Há um novo link aguardando sua aprovação em \"{1}\".",
            "Link aprovado", "O link que você enviou para \"{1}\" foi aprovado.",
            "Link não aprovado", "O link que você enviou para \"{1}\" não foi aprovado."),
        ["vi"] = new(
            "Cảm xúc mới", "{0} đã bày tỏ cảm xúc với liên kết của bạn trong \"{1}\".",
            "Bình luận mới", "{0} đã bình luận về liên kết của bạn trong \"{1}\".",
            "Yêu cầu phê duyệt", "Có liên kết mới đang chờ bạn phê duyệt trong \"{1}\".",
            "Liên kết đã được phê duyệt", "Liên kết bạn gửi đến \"{1}\" đã được phê duyệt.",
            "Liên kết không được phê duyệt", "Liên kết bạn gửi đến \"{1}\" không được phê duyệt."),
        ["th"] = new(
            "รีแอคชันใหม่", "{0} แสดงความรู้สึกต่อลิงก์ของคุณใน \"{1}\"",
            "ความคิดเห็นใหม่", "{0} แสดงความคิดเห็นในลิงก์ของคุณใน \"{1}\"",
            "คำขออนุมัติ", "มีลิงก์ใหม่รอการอนุมัติจากคุณใน \"{1}\"",
            "ลิงก์ได้รับการอนุมัติ", "ลิงก์ที่คุณส่งไปยัง \"{1}\" ได้รับการอนุมัติแล้ว",
            "ลิงก์ไม่ได้รับการอนุมัติ", "ลิงก์ที่คุณส่งไปยัง \"{1}\" ไม่ได้รับการอนุมัติ"),
        ["id"] = new(
            "Reaksi baru", "{0} memberi reaksi pada tautan Anda di \"{1}\".",
            "Komentar baru", "{0} mengomentari tautan Anda di \"{1}\".",
            "Permintaan persetujuan", "Ada tautan baru yang menunggu persetujuan Anda di \"{1}\".",
            "Tautan disetujui", "Tautan yang Anda kirim ke \"{1}\" telah disetujui.",
            "Tautan tidak disetujui", "Tautan yang Anda kirim ke \"{1}\" tidak disetujui."),
        ["ru"] = new(
            "Новая реакция", "{0} реагирует на вашу ссылку в «{1}».",
            "Новый комментарий", "{0} комментирует вашу ссылку в «{1}».",
            "Запрос на одобрение", "В «{1}» новая ссылка ждёт вашего одобрения.",
            "Ссылка одобрена", "Ссылка, которую вы отправили в «{1}», одобрена.",
            "Ссылка не одобрена", "Ссылка, которую вы отправили в «{1}», не одобрена."),
        ["tr"] = new(
            "Yeni tepki", "{0}, \"{1}\" koleksiyonundaki bağlantınıza tepki verdi.",
            "Yeni yorum", "{0}, \"{1}\" koleksiyonundaki bağlantınıza yorum yaptı.",
            "Onay isteği", "\"{1}\" koleksiyonunda onayınızı bekleyen yeni bir bağlantı var.",
            "Bağlantı onaylandı", "\"{1}\" koleksiyonuna gönderdiğiniz bağlantı onaylandı.",
            "Bağlantı onaylanmadı", "\"{1}\" koleksiyonuna gönderdiğiniz bağlantı onaylanmadı."),
        ["ar"] = new(
            "تفاعل جديد", "تفاعل {0} مع رابطك في \"{1}\".",
            "تعليق جديد", "علّق {0} على رابطك في \"{1}\".",
            "طلب موافقة", "يوجد رابط جديد بانتظار موافقتك في \"{1}\".",
            "تمت الموافقة على الرابط", "تمت الموافقة على الرابط الذي أرسلته إلى \"{1}\".",
            "لم تتم الموافقة على الرابط", "لم تتم الموافقة على الرابط الذي أرسلته إلى \"{1}\"."),
        ["hi"] = new(
            "नई प्रतिक्रिया", "{0} ने \"{1}\" में आपके लिंक पर प्रतिक्रिया दी है।",
            "नई टिप्पणी", "{0} ने \"{1}\" में आपके लिंक पर टिप्पणी की है।",
            "मंज़ूरी का अनुरोध", "\"{1}\" में एक नया लिंक आपकी मंज़ूरी की प्रतीक्षा में है।",
            "लिंक मंज़ूर हुआ", "\"{1}\" में भेजा गया आपका लिंक मंज़ूर हो गया है।",
            "लिंक मंज़ूर नहीं हुआ", "\"{1}\" में भेजा गया आपका लिंक मंज़ूर नहीं हुआ।"),
    };

    /// <summary>FriendRequestAccepted / FriendRequestRejected: {0} = who answered the recipient's request.</summary>
    private sealed record FriendAnswerTexts(string AcceptedTitle, string AcceptedBody, string RejectedTitle, string RejectedBody);

    private static readonly Dictionary<string, FriendAnswerTexts> FriendAnswerByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("친구 요청 수락", "{0}님이 친구 요청을 수락했어요.", "친구 요청 거절", "{0}님이 친구 요청을 거절했어요."),
        ["en"] = new("Friend request accepted", "{0} accepted your friend request.", "Friend request declined", "{0} declined your friend request."),
        ["ja"] = new("友達申請が承認されました", "{0}さんが友達申請を承認しました。", "友達申請が断られました", "{0}さんが友達申請を断りました。"),
        ["zh-Hans"] = new("好友申请已通过", "{0} 接受了你的好友申请。", "好友申请被拒绝", "{0} 拒绝了你的好友申请。"),
        ["zh-Hant"] = new("好友邀請已接受", "{0} 接受了你的好友邀請。", "好友邀請被拒絕", "{0} 拒絕了你的好友邀請。"),
        ["es"] = new("Solicitud aceptada", "{0} aceptó tu solicitud de amistad.", "Solicitud rechazada", "{0} rechazó tu solicitud de amistad."),
        ["fr"] = new("Demande acceptée", "{0} a accepté votre demande d’ami.", "Demande refusée", "{0} a refusé votre demande d’ami."),
        ["de"] = new("Anfrage angenommen", "{0} hat deine Freundschaftsanfrage angenommen.", "Anfrage abgelehnt", "{0} hat deine Freundschaftsanfrage abgelehnt."),
        ["it"] = new("Richiesta accettata", "{0} ha accettato la tua richiesta di amicizia.", "Richiesta rifiutata", "{0} ha rifiutato la tua richiesta di amicizia."),
        ["pt-BR"] = new("Pedido aceito", "{0} aceitou seu pedido de amizade.", "Pedido recusado", "{0} recusou seu pedido de amizade."),
        ["vi"] = new("Đã chấp nhận lời mời", "{0} đã chấp nhận lời mời kết bạn của bạn.", "Lời mời bị từ chối", "{0} đã từ chối lời mời kết bạn của bạn."),
        ["th"] = new("คำขอเป็นเพื่อนได้รับการยอมรับ", "{0} ยอมรับคำขอเป็นเพื่อนของคุณแล้ว", "คำขอเป็นเพื่อนถูกปฏิเสธ", "{0} ปฏิเสธคำขอเป็นเพื่อนของคุณ"),
        ["id"] = new("Permintaan diterima", "{0} menerima permintaan pertemanan Anda.", "Permintaan ditolak", "{0} menolak permintaan pertemanan Anda."),
        ["ru"] = new("Заявка принята", "{0} принимает вашу заявку в друзья.", "Заявка отклонена", "{0} отклоняет вашу заявку в друзья."),
        ["tr"] = new("İstek kabul edildi", "{0} arkadaşlık isteğinizi kabul etti.", "İstek reddedildi", "{0} arkadaşlık isteğinizi reddetti."),
        ["ar"] = new("تم قبول الطلب", "قبل {0} طلب صداقتك.", "تم رفض الطلب", "رفض {0} طلب صداقتك."),
        ["hi"] = new("अनुरोध स्वीकार हुआ", "{0} ने आपका मित्र अनुरोध स्वीकार कर लिया है।", "अनुरोध अस्वीकार हुआ", "{0} ने आपका मित्र अनुरोध अस्वीकार कर दिया है।"),
    };

    private static readonly Dictionary<string, Texts> ByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("친구 신청", "{0}님이 친구 신청을 보냈어요.", "컬렉션 공유", "{0}님이 '{1}' 컬렉션을 공유했어요."),
        ["en"] = new("Friend request", "{0} sent you a friend request.", "Shared collection", "{0} shared the collection \"{1}\" with you."),
        ["ja"] = new("友達申請", "{0}さんから友達申請が届きました。", "コレクションの共有", "{0}さんがコレクション「{1}」を共有しました。"),
        ["zh-Hans"] = new("好友申请", "{0} 向你发送了好友申请。", "合集共享", "{0} 与你共享了合集「{1}」。"),
        ["zh-Hant"] = new("好友邀請", "{0} 向你送出了好友邀請。", "合集共享", "{0} 與你共享了合集「{1}」。"),
        ["es"] = new("Solicitud de amistad", "{0} te envió una solicitud de amistad.", "Colección compartida", "{0} compartió contigo la colección «{1}»."),
        ["fr"] = new("Demande d’ami", "{0} vous a envoyé une demande d’ami.", "Collection partagée", "{0} a partagé la collection « {1} » avec vous."),
        ["de"] = new("Freundschaftsanfrage", "{0} hat dir eine Freundschaftsanfrage gesendet.", "Geteilte Sammlung", "{0} hat die Sammlung „{1}“ mit dir geteilt."),
        ["it"] = new("Richiesta di amicizia", "{0} ti ha inviato una richiesta di amicizia.", "Raccolta condivisa", "{0} ha condiviso con te la raccolta «{1}»."),
        ["pt-BR"] = new("Pedido de amizade", "{0} enviou um pedido de amizade para você.", "Coleção compartilhada", "{0} compartilhou a coleção \"{1}\" com você."),
        ["vi"] = new("Lời mời kết bạn", "{0} đã gửi cho bạn lời mời kết bạn.", "Bộ sưu tập được chia sẻ", "{0} đã chia sẻ bộ sưu tập \"{1}\" với bạn."),
        ["th"] = new("คำขอเป็นเพื่อน", "{0} ส่งคำขอเป็นเพื่อนถึงคุณ", "คอลเลกชันที่แชร์", "{0} แชร์คอลเลกชัน \"{1}\" กับคุณ"),
        ["id"] = new("Permintaan pertemanan", "{0} mengirimi Anda permintaan pertemanan.", "Koleksi dibagikan", "{0} membagikan koleksi \"{1}\" dengan Anda."),
        ["ru"] = new("Заявка в друзья", "{0} отправляет вам заявку в друзья.", "Общая коллекция", "{0} делится с вами коллекцией «{1}»."),
        ["tr"] = new("Arkadaşlık isteği", "{0} size arkadaşlık isteği gönderdi.", "Paylaşılan koleksiyon", "{0} sizinle \"{1}\" koleksiyonunu paylaştı."),
        ["ar"] = new("طلب صداقة", "أرسل إليك {0} طلب صداقة.", "مجموعة مشتركة", "شارك {0} معك المجموعة \"{1}\"."),
        ["hi"] = new("मित्र अनुरोध", "{0} ने आपको मित्र अनुरोध भेजा है।", "शेयर किया गया संग्रह", "{0} ने आपके साथ \"{1}\" संग्रह शेयर किया है।"),
    };

    private static readonly Dictionary<string, string> BaseLanguageFallback = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh"] = "zh-Hans",
        ["pt"] = "pt-BR",
    };

    private sealed record ModerationText(string WarningTitle, string WarningBody, string ResultTitle, string ResultBody);

    // 이용 안내 / 신고 처리 결과: the push only says that there is a message - the operator's words are read in the app, never put on a lock screen.
    private static readonly Dictionary<string, ModerationText> ModerationByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = new("Juple 운영팀 안내", "운영팀의 안내가 도착했어요. 앱에서 확인해 주세요.", "신고 처리 결과", "신고하신 내용의 검토가 끝났어요."),
        ["en"] = new("Juple notice", "You have a message from the Juple team. Open the app to read it.", "Report reviewed", "The report you sent has been reviewed."),
        ["ja"] = new("Juple のご案内", "運営チームからのご案内があります。アプリで確認してください。", "通報の処理結果", "ご報告いただいた内容の確認が完了しました。"),
        ["zh-Hans"] = new("Juple 使用提示", "你收到一条来自运营团队的提示，请在应用中查看。", "举报处理结果", "你提交的举报已审核完毕。"),
        ["zh-Hant"] = new("Juple 使用提示", "你收到一則來自營運團隊的提示，請在 App 中查看。", "檢舉處理結果", "你提交的檢舉已審核完畢。"),
        ["es"] = new("Aviso de Juple", "Tienes un mensaje del equipo de Juple. Ábrelo en la app.", "Resultado de tu denuncia", "Hemos revisado la denuncia que enviaste."),
        ["fr"] = new("Avis Juple", "Vous avez un message de l’équipe Juple. Ouvrez l’app pour le lire.", "Résultat de votre signalement", "Le signalement que vous avez envoyé a été examiné."),
        ["de"] = new("Juple-Hinweis", "Du hast eine Nachricht vom Juple-Team. Öffne die App, um sie zu lesen.", "Ergebnis deiner Meldung", "Die von dir gesendete Meldung wurde geprüft."),
        ["it"] = new("Avviso di Juple", "Hai un messaggio dal team di Juple. Aprilo nell’app.", "Esito della segnalazione", "La segnalazione che hai inviato è stata esaminata."),
        ["pt-BR"] = new("Aviso do Juple", "Você tem uma mensagem da equipe do Juple. Abra o app para ler.", "Resultado da sua denúncia", "A denúncia que você enviou foi analisada."),
        ["vi"] = new("Thông báo từ Juple", "Bạn có thông báo từ đội ngũ Juple. Hãy mở ứng dụng để xem.", "Kết quả báo cáo", "Báo cáo bạn đã gửi đã được xem xét."),
        ["th"] = new("ประกาศจาก Juple", "คุณมีข้อความจากทีม Juple เปิดแอปเพื่ออ่าน", "ผลการตรวจสอบรายงาน", "รายงานที่คุณส่งได้รับการตรวจสอบแล้ว"),
        ["id"] = new("Pemberitahuan Juple", "Anda mendapat pesan dari tim Juple. Buka aplikasi untuk membacanya.", "Hasil laporan", "Laporan yang Anda kirim telah ditinjau."),
        ["ru"] = new("Уведомление Juple", "У вас сообщение от команды Juple. Откройте приложение, чтобы прочитать.", "Результат жалобы", "Ваша жалоба рассмотрена."),
        ["tr"] = new("Juple bildirimi", "Juple ekibinden bir mesajınız var. Okumak için uygulamayı açın.", "Şikâyet sonucu", "Gönderdiğiniz şikâyet incelendi."),
        ["ar"] = new("إشعار من Juple", "لديك رسالة من فريق Juple. افتح التطبيق لقراءتها.", "نتيجة البلاغ", "تمت مراجعة البلاغ الذي أرسلته."),
        ["hi"] = new("Juple सूचना", "आपको Juple टीम का संदेश मिला है। पढ़ने के लिए ऐप खोलें।", "रिपोर्ट का परिणाम", "आपके द्वारा भेजी गई रिपोर्ट की समीक्षा हो गई है।"),
    };

    private static readonly Dictionary<string, (string Title, string Body)> SupportAnswerByLocale = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ko"] = ("문의사항에 답변이 등록되었어요.", "문의하신 내용에 대한 답변을 확인해 주세요."),
        ["en"] = ("Your inquiry has been answered.", "Check the reply to your inquiry."),
        ["ja"] = ("お問い合わせに回答が届きました。", "お問い合わせ内容への回答をご確認ください。"),
        ["zh-Hans"] = ("你的咨询已收到回复。", "请查看针对你咨询内容的回复。"),
        ["zh-Hant"] = ("你的詢問已收到回覆。", "請查看針對你詢問內容的回覆。"),
        ["es"] = ("Tu consulta tiene respuesta.", "Consulta la respuesta a lo que nos preguntaste."),
        ["fr"] = ("Votre demande a reçu une réponse.", "Consultez la réponse à votre demande."),
        ["de"] = ("Deine Anfrage wurde beantwortet.", "Sieh dir die Antwort auf deine Anfrage an."),
        ["it"] = ("La tua richiesta ha ricevuto risposta.", "Leggi la risposta alla tua richiesta."),
        ["pt-BR"] = ("Sua dúvida foi respondida.", "Confira a resposta à sua mensagem."),
        ["vi"] = ("Câu hỏi của bạn đã được trả lời.", "Hãy xem phản hồi cho nội dung bạn đã hỏi."),
        ["th"] = ("คำถามของคุณได้รับคำตอบแล้ว", "โปรดตรวจสอบคำตอบสำหรับเรื่องที่คุณสอบถาม"),
        ["id"] = ("Pertanyaan Anda sudah dijawab.", "Lihat jawaban atas pertanyaan Anda."),
        ["ru"] = ("На ваше обращение ответили.", "Посмотрите ответ на ваш вопрос."),
        ["tr"] = ("Sorunuz yanıtlandı.", "İlettiğiniz konuya verilen yanıta göz atın."),
        ["ar"] = ("تم الرد على استفسارك.", "اطّلع على الرد على استفسارك."),
        ["hi"] = ("आपकी पूछताछ का जवाब आ गया है।", "अपनी पूछताछ पर मिला जवाब देखें।"),
    };

    /// <param name="itemCount">CollectionItemsAdded only: how many links the one operation added.</param>
    /// <param name="viaPublicLink">CollectionItemsAdded only: added through the public link - the adder is never named.</param>
    public static (string Title, string Body) For(
        NotificationType type, string? locale, string actorName, string collectionName, int itemCount = 1, bool viaPublicLink = false)
    {
        if (type is NotificationType.AdminWarning or NotificationType.ReportResultNotice)
        {
            var moderation = Resolve(ModerationByLocale, locale);
            return type == NotificationType.AdminWarning ? (moderation.WarningTitle, moderation.WarningBody) : (moderation.ResultTitle, moderation.ResultBody);
        }

        if (type == NotificationType.SupportInquiryAnswered)
        {
            return Resolve(SupportAnswerByLocale, locale);
        }

        if (type == NotificationType.CollectionItemsAdded)
        {
            var items = Resolve(ItemsByLocale, locale);
            var body = itemCount > 1 ? items.Many
                : viaPublicLink ? items.Public
                : string.IsNullOrEmpty(actorName) ? items.One
                : items.By;
            return (items.Title, string.Format(CultureInfo.InvariantCulture, body, actorName, Shorten(collectionName), itemCount));
        }

        if (type == NotificationType.CollectionLinkShared)
        {
            var link = Resolve(LinkByLocale, locale);
            return (link.Title, string.Format(CultureInfo.InvariantCulture, link.Body, actorName, Shorten(collectionName)));
        }

        if (type is NotificationType.JoinRequestReceived or NotificationType.JoinRequestApproved or NotificationType.JoinRequestRejected)
        {
            var join = Resolve(JoinByLocale, locale);
            var (joinTitle, joinBody) = type switch
            {
                NotificationType.JoinRequestReceived => (join.RequestTitle, join.RequestBody),
                NotificationType.JoinRequestApproved => (join.ApprovedTitle, join.ApprovedBody),
                _ => (join.RejectedTitle, join.RejectedBody),
            };
            return (joinTitle, string.Format(CultureInfo.InvariantCulture, joinBody, actorName, Shorten(collectionName)));
        }

        if (type is NotificationType.CommentReplyReceived or NotificationType.CommentLikeReceived)
        {
            var thread = Resolve(ThreadByLocale, locale);
            return type == NotificationType.CommentReplyReceived
                ? (thread.ReplyTitle, string.Format(CultureInfo.InvariantCulture, thread.ReplyBody, actorName))
                : (thread.LikeTitle, string.Format(CultureInfo.InvariantCulture, thread.LikeBody, actorName));
        }

        if (type is NotificationType.CollectionItemReactionReceived
            or NotificationType.CollectionItemCommentReceived
            or NotificationType.CollectionLinkSubmissionReceived
            or NotificationType.CollectionLinkSubmissionApproved
            or NotificationType.CollectionLinkSubmissionRejected)
        {
            var collaboration = Resolve(CollaborationByLocale, locale);
            var (title, body) = type switch
            {
                NotificationType.CollectionItemReactionReceived => (collaboration.ReactionTitle, collaboration.ReactionBody),
                NotificationType.CollectionItemCommentReceived => (collaboration.CommentTitle, collaboration.CommentBody),
                NotificationType.CollectionLinkSubmissionReceived => (collaboration.SubmissionTitle, collaboration.SubmissionBody),
                NotificationType.CollectionLinkSubmissionApproved => (collaboration.ApprovedTitle, collaboration.ApprovedBody),
                _ => (collaboration.RejectedTitle, collaboration.RejectedBody),
            };
            return (title, string.Format(CultureInfo.InvariantCulture, body, actorName, Shorten(collectionName)));
        }

        if (type is NotificationType.FriendRequestAccepted or NotificationType.FriendRequestRejected)
        {
            var answer = Resolve(FriendAnswerByLocale, locale);
            return type == NotificationType.FriendRequestAccepted
                ? (answer.AcceptedTitle, string.Format(CultureInfo.InvariantCulture, answer.AcceptedBody, actorName))
                : (answer.RejectedTitle, string.Format(CultureInfo.InvariantCulture, answer.RejectedBody, actorName));
        }

        var texts = Resolve(ByLocale, locale);
        return type ==NotificationType.CollectionInvitationReceived
            ? (texts.InviteTitle, string.Format(CultureInfo.InvariantCulture, texts.InviteBody, actorName, collectionName))
            : (texts.FriendTitle, string.Format(CultureInfo.InvariantCulture, texts.FriendBody, actorName));
    }

    /// <summary>Cut on whole user-perceived characters (never mid-emoji/surrogate pair), then "…".</summary>
    public static string Shorten(string collectionName)
    {
        var info = new StringInfo(collectionName);
        return info.LengthInTextElements <= CollectionNameMaxLength
            ? collectionName
            : info.SubstringByTextElements(0, CollectionNameMaxLength - 1).TrimEnd() + "…";
    }

    private static T Resolve<T>(Dictionary<string, T> byLocale, string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale))
        {
            return byLocale["en"];
        }

        if (byLocale.TryGetValue(locale, out var exact))
        {
            return exact;
        }

        var baseLanguage = locale.Split('-', '_')[0];
        if (BaseLanguageFallback.TryGetValue(baseLanguage, out var mapped))
        {
            return byLocale[mapped];
        }

        return byLocale.TryGetValue(baseLanguage, out var byBase) ? byBase : byLocale["en"];
    }
}
