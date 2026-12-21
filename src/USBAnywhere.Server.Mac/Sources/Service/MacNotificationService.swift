import Foundation
#if canImport(UserNotifications)
import UserNotifications
#endif

/// Safe macOS notification wrapper that only touches UNUserNotificationCenter when
/// running inside a real .app bundle, avoiding crashes in CLI and unit-test contexts.
public enum MacNotificationService {
    public static var canDeliverInCurrentProcess: Bool {
        guard Bundle.main.bundleURL.pathExtension == "app",
              let bundleId = Bundle.main.bundleIdentifier,
              !bundleId.isEmpty else {
            return false
        }
        return true
    }

    public static func notify(title: String, body: String, enabled: Bool) {
        guard enabled, canDeliverInCurrentProcess else { return }
        #if canImport(UserNotifications) && os(macOS)
        let center = UNUserNotificationCenter.current()
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        let request = UNNotificationRequest(
            identifier: UUID().uuidString,
            content: content,
            trigger: nil
        )
        center.requestAuthorization(options: [.alert, .sound]) { granted, _ in
            if granted {
                center.add(request, withCompletionHandler: nil)
            }
        }
        #endif
    }
}
