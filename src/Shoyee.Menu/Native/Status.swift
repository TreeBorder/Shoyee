import Foundation

// daemon.status 的线上形状（UTF-8 JSON，camelCase）。
// 只声明菜单栏用得到的字段；多出来的字段由 Codable 忽略。

struct LaneStatus: Codable {
    let id: String
    let channel: String
    let mode: String
    let displayName: String?
    let connected: Bool
    let activeSessionId: String?
    let lastError: String?
}

struct DaemonStatus: Codable {
    let version: String
    let uptimeSeconds: Int
    let socketPath: String
    let lanes: [LaneStatus]
}

// 路径规则与 C# 的 ShoyeePaths 保持一致：默认 ~/Library/Application Support/Shoyee，SHOYEE_HOME 可覆盖。
enum AppPaths {
    static var home: URL {
        if let custom = ProcessInfo.processInfo.environment["SHOYEE_HOME"], !custom.isEmpty {
            return URL(fileURLWithPath: custom)
        }
        return URL(fileURLWithPath: NSHomeDirectory())
            .appendingPathComponent("Library/Application Support/Shoyee")
    }

    /// Serilog 按天滚动：daemon-yyyyMMdd.log（保留最近 3 个）。
    static var logFile: URL {
        let directory = logDirectory
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyyMMdd"
        let today = directory.appendingPathComponent("daemon-\(formatter.string(from: Date())).log")
        let manager = FileManager.default
        if manager.fileExists(atPath: today.path) {
            return today
        }

        // 跨天/时区边界上取目录里最新的 daemon-*.log，避免菜单指向不存在的文件
        let files = (try? manager.contentsOfDirectory(
            at: directory,
            includingPropertiesForKeys: [.contentModificationDateKey]))?
            .filter { $0.lastPathComponent.hasPrefix("daemon-") && $0.pathExtension == "log" }
        return files?.max { lhs, rhs in
            let left = (try? lhs.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            let right = (try? rhs.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            return left < right
        } ?? today
    }

    static var logDirectory: URL { home.appendingPathComponent("logs") }

    static var socketFile: URL { home.appendingPathComponent("run/shoyee.sock") }
}
