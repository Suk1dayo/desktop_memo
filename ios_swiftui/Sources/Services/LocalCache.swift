import Foundation

struct CachedSnapshot: Codable {
    var user: AuthUser?
    var syncVersion: Int
    var data: AppData
    var deletedIds: SyncTombstones
}

enum LocalCache {
    static let builtInServerUrl: String = {
        if let raw = Bundle.main.object(forInfoDictionaryKey: "DMServerURL") as? String {
            let clean = raw.trimmingCharacters(in: .whitespacesAndNewlines)
                .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
            if !clean.isEmpty { return clean }
        }
        return "http://62.234.140.206"
    }()

    private static var cacheFileUrl: URL? {
        guard let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first else {
            return nil
        }
        return dir
            .appendingPathComponent("DesktopMemo", isDirectory: true)
            .appendingPathComponent("cache_v3.json", isDirectory: false)
    }

    static func loadServerUrl() -> String {
        builtInServerUrl
    }

    static func loadSnapshot() -> CachedSnapshot? {
        guard let url = cacheFileUrl, FileManager.default.fileExists(atPath: url.path) else {
            return nil
        }
        do {
            let raw = try Data(contentsOf: url)
            return try JSONDecoder().decode(CachedSnapshot.self, from: raw)
        } catch {
            return nil
        }
    }

    static func saveSnapshot(_ snapshot: CachedSnapshot) {
        guard let url = cacheFileUrl else { return }
        do {
            let folder = url.deletingLastPathComponent()
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let encoded = try JSONEncoder().encode(snapshot)
            try encoded.write(to: url, options: .atomic)
        } catch {
            // Ignore cache write errors silently
        }
    }

    static func clearSessionAndCache() {
        KeychainHelper.deleteToken()
        if let url = cacheFileUrl {
            try? FileManager.default.removeItem(at: url)
        }
    }
}
