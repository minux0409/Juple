import Foundation
import Security

/// The signed-in Juple session as the app shares it with this extension (src/share/shareExtensionSession.ts): one Keychain item in
/// the App Group's access group, written by the app on sign-in / token renewal / start and deleted on every sign-out. It holds the
/// refresh token and the public, non-secret settings needed to use it (Entra token endpoint and client id, API base, web host).
///
/// Version 1 (Microsoft Entra): the app's own refresh token; nothing is written back, a renewed token stays in memory for this one
/// share. Version 2 (Juple's Google / Apple sign-in): a separate, restricted session made for this extension, never the app's token.
/// Its refresh token is single-use, so the rotated one is written back to the item before it is used.
struct ShareSession: Decodable {
  let version: Int
  let refreshToken: String
  let tokenEndpoint: String
  let clientId: String
  let scopes: [String]
  let apiBaseUrl: String
  let publicWebHost: String?

  static let keychainService = "com.juple.app.share-extension.session"

  /// Nil when signed out (no item), the item is unreadable, or it is not a usable https configuration.
  static func load() -> ShareSession? {
    let query: [String: Any] = [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: keychainService,
      kSecAttrAccessGroup as String: PendingShareStore.appGroupIdentifier,
      kSecReturnData as String: true,
      kSecMatchLimit as String: kSecMatchLimitOne,
    ]
    var item: CFTypeRef?
    guard SecItemCopyMatching(query as CFDictionary, &item) == errSecSuccess, let data = item as? Data,
      let session = try? JSONDecoder().decode(ShareSession.self, from: data), session.version == 1 || session.version == 2, !session.refreshToken.isEmpty,
      URL(string: session.tokenEndpoint)?.scheme == "https", let api = URL(string: session.apiBaseUrl), api.scheme == "https" || api.host == "localhost"
    else { return nil }
    return session
  }
}

enum ShareAuthError: Error {
  /// The session no longer works (revoked, expired): the person has to sign in to Juple again.
  case sessionExpired
  case unavailable
}

/// A short-lived access token for this share: the OAuth refresh grant against the same sign-in service and public client the app
/// uses. The access token never leaves memory and nothing is logged.
enum ShareAccessToken {
  static func fetch(for session: ShareSession, urlSession: URLSession) async throws -> String {
    var response = try await refresh(session, token: session.refreshToken, urlSession: urlSession)
    // Juple tokens are single-use: another share may have used this one a moment ago. Try the stored successor once.
    var used = session.refreshToken
    if session.version == 2, response.reason == "refresh_conflict", let latest = ShareSession.load()?.refreshToken, latest != used {
      used = latest
      response = try await refresh(session, token: latest, urlSession: urlSession)
    }
    if (200..<300).contains(response.status), let token = response.accessToken, !token.isEmpty {
      if session.version == 2, let rotated = response.refreshToken, !rotated.isEmpty {
        ShareSessionStore.replace(refreshToken: used, with: rotated)
      }
      return token
    }
    if session.version == 2 {
      // Only an ended session signs the extension out; anything else keeps it for the next share.
      guard response.reason == "session_ended" else { throw ShareAuthError.unavailable }
      // The app then issues a new one (or asks the person to sign in again).
      ShareSessionStore.remove(ifRefreshTokenIs: used)
      throw ShareAuthError.sessionExpired
    }
    // invalid_grant and friends: the refresh token itself is no longer accepted.
    if (400..<500).contains(response.status) {
      throw ShareAuthError.sessionExpired
    }
    throw ShareAuthError.unavailable
  }

  private struct TokenResponse {
    let status: Int
    let accessToken: String?
    let refreshToken: String?
    let reason: String?
  }

  private static func refresh(_ session: ShareSession, token: String, urlSession: URLSession) async throws -> TokenResponse {
    guard let endpoint = URL(string: session.tokenEndpoint) else { throw ShareAuthError.unavailable }
    var request = URLRequest(url: endpoint, timeoutInterval: 20)
    request.httpMethod = "POST"
    request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
    var form = URLComponents()
    form.queryItems = [
      URLQueryItem(name: "grant_type", value: "refresh_token"),
      URLQueryItem(name: "client_id", value: session.clientId),
      URLQueryItem(name: "refresh_token", value: token),
    ]
    if !session.scopes.isEmpty {
      form.queryItems?.append(URLQueryItem(name: "scope", value: session.scopes.joined(separator: " ")))
    }
    // URLComponents leaves "+" alone; in a form body it would read as a space.
    request.httpBody = form.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B").data(using: .utf8)

    let (data, response): (Data, URLResponse)
    do {
      (data, response) = try await urlSession.data(for: request)
    } catch {
      throw ShareAuthError.unavailable
    }
    let body = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    return TokenResponse(
      status: (response as? HTTPURLResponse)?.statusCode ?? 0,
      accessToken: body?["access_token"] as? String,
      refreshToken: body?["refresh_token"] as? String,
      reason: body?["juple_reason"] as? String
    )
  }
}

/// Writing back the extension's own session (version 2 only). Both calls act only while the item still holds the token that was
/// used, so a session the app has just replaced is never overwritten or removed.
enum ShareSessionStore {
  static func replace(refreshToken used: String, with rotated: String) {
    guard var payload = read(), payload["refreshToken"] as? String == used else { return }
    payload["refreshToken"] = rotated
    payload["refreshedAt"] = Int(Date().timeIntervalSince1970)
    guard let data = try? JSONSerialization.data(withJSONObject: payload) else { return }
    SecItemUpdate(query() as CFDictionary, [kSecValueData as String: data] as CFDictionary)
  }

  static func remove(ifRefreshTokenIs used: String) {
    guard read()?["refreshToken"] as? String == used else { return }
    SecItemDelete(query() as CFDictionary)
  }

  private static func query() -> [String: Any] {
    [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: ShareSession.keychainService,
      kSecAttrAccessGroup as String: PendingShareStore.appGroupIdentifier,
    ]
  }

  private static func read() -> [String: Any]? {
    var search = query()
    search[kSecReturnData as String] = true
    search[kSecMatchLimit as String] = kSecMatchLimitOne
    var item: CFTypeRef?
    guard SecItemCopyMatching(search as CFDictionary, &item) == errSecSuccess, let data = item as? Data else { return nil }
    return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
  }
}
