import UIKit

/// Juple's colors (src/theme/tokens.ts), light and dark.
enum SharePalette {
  /// BRAND_PRIMARY (#6751FC) in both themes, as the app.
  static let brand = dynamic(light: 0x6751FC, dark: 0x6751FC)
  static let brandSoft = dynamic(light: 0xEEEBFF, dark: 0x26224A)
  static let brandText = dynamic(light: 0x5A44EE, dark: 0xA99BFF)
  static let onBrand = dynamic(light: 0xFFFFFF, dark: 0xFFFFFF)
  static let background = dynamic(light: 0xF7F9FC, dark: 0x101318)
  static let surface = dynamic(light: 0xFFFFFF, dark: 0x181C23)
  static let surfaceMuted = dynamic(light: 0xF1F4F9, dark: 0x20252E)
  static let border = dynamic(light: 0xDDE4EF, dark: 0x313846)
  static let textPrimary = dynamic(light: 0x111111, dark: 0xF2F4F7)
  static let textSecondary = dynamic(light: 0x666666, dark: 0xA9B1BE)
  /// textMuted: a disabled button's label (the app's disabled 저장: border background, muted label).
  static let textMuted = dynamic(light: 0x6B7280, dark: 0x8D95A3)
  /// dangerText: an error line on a normal surface.
  static let danger = dynamic(light: 0xB42318, dark: 0xFF8A8A)

  private static func dynamic(light: Int, dark: Int) -> UIColor {
    UIColor { $0.userInterfaceStyle == .dark ? color(dark) : color(light) }
  }

  private static func color(_ hex: Int) -> UIColor {
    UIColor(red: CGFloat((hex >> 16) & 0xFF) / 255, green: CGFloat((hex >> 8) & 0xFF) / 255, blue: CGFloat(hex & 0xFF) / 255, alpha: 1)
  }
}

/// Which of Juple's 17 languages this extension speaks: the one chosen in the app, else the device's preferred languages matched the
/// way the app matches them (src/i18n/index.ts resolveSystemLanguage), else English. Info.plist's CFBundleLocalizations and the
/// .lproj folders list the same set.
enum ShareLanguage {
  static let supported = ["ko", "en", "ja", "zh-Hans", "zh-Hant", "es", "fr", "de", "it", "pt-BR", "vi", "th", "id", "ru", "tr", "ar", "hi"]

  static var current: String {
    if let chosen = PendingShareStore.appLanguage, supported.contains(chosen) { return chosen }
    return resolve(Locale.preferredLanguages)
  }

  static func resolve(_ preferred: [String]) -> String {
    for tag in preferred {
      let parts = tag.split(separator: "-").map(String.init)
      guard let code = parts.first?.lowercased() else { continue }
      if code == "zh" {
        if parts.contains("Hant") { return "zh-Hant" }
        if parts.contains("Hans") { return "zh-Hans" }
        return parts.contains(where: ["TW", "HK", "MO"].contains) ? "zh-Hant" : "zh-Hans"
      }
      if code == "pt" { return "pt-BR" }
      if supported.contains(code) { return code }
    }
    return "en"
  }

  static var bundle: Bundle {
    Bundle.main.path(forResource: current, ofType: "lproj").flatMap(Bundle.init(path:)) ?? .main
  }
}

/// The direction of the sheet's own language. iOS lays an extension out by the DEVICE's language, so when the language chosen in the
/// app reads the other way (Arabic on a non-Arabic device, or the reverse) the views are told here. When both agree - every
/// left-to-right language on a left-to-right device - nothing is touched.
enum ShareLayout {
  static var isRightToLeft: Bool {
    Locale.characterDirection(forLanguage: ShareLanguage.current) == .rightToLeft
  }

  private static var differsFromSystem: Bool {
    isRightToLeft != (UIView.userInterfaceLayoutDirection(for: .unspecified) == .rightToLeft)
  }

  /// A view and everything in it (the attribute is not inherited). A view that already states its own direction (a URL, forced
  /// left to right) keeps it; only its alignment follows the sheet.
  static func apply(to view: UIView) {
    guard differsFromSystem else { return }
    let rightToLeft = isRightToLeft
    if view.semanticContentAttribute == .unspecified {
      view.semanticContentAttribute = rightToLeft ? .forceRightToLeft : .forceLeftToRight
    }
    let natural: NSTextAlignment = rightToLeft ? .right : .left
    if let label = view as? UILabel, label.textAlignment == .natural { label.textAlignment = natural }
    if let field = view as? UITextField, field.textAlignment == .natural { field.textAlignment = natural }
    if let text = view as? UITextView, text.textAlignment == .natural { text.textAlignment = natural }
    // A button's own title label and image are laid out by the button.
    if view is UIButton { return }
    view.subviews.forEach(apply)
  }
}

enum ShareStrings {
  private static func text(_ key: String) -> String {
    ShareLanguage.bundle.localizedString(forKey: key, value: nil, table: nil)
  }

  /// The same words as the app's agreement.shareTermsRequired.
  static var termsRequired: String { text("share.termsRequired") }

  static var reading: String { text("share.reading") }
  static var connecting: String { text("share.connecting") }
  static var saving: String { text("share.saving") }
  static var noLink: String { text("share.noLink") }
  static var failed: String { text("share.failed") }
  static var signedOut: String { text("share.signedOut") }
  static var sessionExpired: String { text("share.sessionExpired") }
  static var offline: String { text("share.offline") }
  static var collectionLinkNeedsApp: String { text("share.collectionLinkNeedsApp") }
  static var subscriptionRequired: String { text("share.subscriptionRequired") }
  static var invalidLink: String { text("share.invalidLink") }
  static var collectionUnavailable: String { text("share.collectionUnavailable") }
  static var collectionsFailed: String { text("share.collectionsFailed") }
  static var titlePlaceholder: String { text("share.titlePlaceholder") }
  static var collections: String { text("share.collections") }
  static var noCollection: String { text("share.noCollection") }
  static var lockedCollection: String { text("share.lockedCollection") }
  static var memo: String { text("share.memo") }
  static var memoPlaceholder: String { text("share.memoPlaceholder") }
  static var save: String { text("share.save") }
  static var cancel: String { text("share.cancel") }
  static var closeForLater: String { text("share.closeForLater") }
  static var retry: String { text("share.retry") }
  static var done: String { text("share.done") }
  static var close: String { text("share.close") }
  static var password: String { text("share.password") }
  static var unlock: String { text("share.unlock") }
  static var lockPrompt: String { text("share.lockPrompt") }
  static var sharePasswordPrompt: String { text("share.sharePasswordPrompt") }
  static var lockWrongPassword: String { text("share.lockWrongPassword") }
  static var sharePasswordWrong: String { text("share.sharePasswordWrong") }
  static var tooManyAttempts: String { text("share.tooManyAttempts") }
  static var unlockFailed: String { text("share.unlockFailed") }
  static var newCollection: String { text("share.newCollection") }
  static var addNewCollection: String { text("share.addNewCollection") }
  static var collectionSearch: String { text("share.collectionSearch") }
  static var searchEmpty: String { text("share.searchEmpty") }
  static var viewMode: String { text("share.viewMode") }
  static var viewList: String { text("share.viewList") }
  static var viewGrid: String { text("share.viewGrid") }
  static var collectionName: String { text("share.collectionName") }
  static var create: String { text("share.create") }
  static var createFailed: String { text("share.createFailed") }
  static var nameTooLong: String { text("share.nameTooLong") }
  static var preview: String { text("share.preview") }
}

