import AppKit
import Foundation

// 菜单栏：状态一览 + 启停/重载/通知/日志。
// 聊天不在菜单栏里——那是桌面（Avalonia）的事，这里只做「常驻状态入口」。

final class MenuBarApp: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private var statusItem: NSStatusItem!
    private var status: DaemonStatus?
    private var statusError: String?
    private var lastAction: String?
    private var refreshing = false
    private var timer: Timer?

    /// 只有菜单里的「退出菜单栏」算用户主动退出。系统设置改权限后点「退出后重新打开」、
    /// 或别的东西发来 quit 事件，都走同一个 NSApplication 终止路径，只能在这里区分：
    /// 用户主动退出 → exit 0（daemon 认定「不要再拉起」）；其余 → 非 0，让 daemon 三秒后重新拉起。
    private var userQuit = false

    static func run() -> Never {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let delegate = MenuBarApp()
        app.delegate = delegate
        app.run()
        exit(0)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        if let button = statusItem.button {
            button.image = Self.statusImage()
            button.toolTip = "筱"
        }

        let menu = NSMenu()
        menu.delegate = self
        statusItem.menu = menu
        rebuild()

        // 桌面端起来时立刻收掉「正在打开界面…」，不用等下一次 20 秒轮询。
        NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didLaunchApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            guard let self, self.lastAction == Self.openingDesktopMessage,
                  self.isDesktopRunning() else { return }
            self.lastAction = nil
            self.rebuild()
        }

        refresh()
        timer = Timer.scheduledTimer(withTimeInterval: 20, repeats: true) { [weak self] _ in
            self?.refresh()
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        timer?.invalidate()
        // 系统发起的退出（改权限后点「退出后重新打开」、注销、被别的 App 关掉）不是用户不要菜单栏了，
        // 用非 0 退出码让 MenuLauncher 三秒后重新拉起；只有菜单里的「退出菜单栏」才允许退出码 0。
        if !userQuit {
            exit(3)
        }
    }

    /// 菜单栏图标：Resources/menubar.png（由 meinv.svg 渲染的剪影）。
    /// 用模板色，跟着菜单栏明暗自动反色；资源缺失时退回 SF Symbol。
    private static func statusImage() -> NSImage? {
        guard let url = Bundle.main.url(forResource: "menubar", withExtension: "png"),
              let image = NSImage(contentsOf: url) else {
            let fallback = NSImage(systemSymbolName: "sparkles", accessibilityDescription: "筱")
            fallback?.isTemplate = true
            return fallback
        }

        image.isTemplate = true
        image.size = NSSize(width: 17, height: 17)
        return image
    }

    // MARK: - 刷新

    /// 菜单将要打开时先拿一次最新状态（下拉里先显示上一次的结果，刷新回来再重建）。
    func menuWillOpen(_ menu: NSMenu) {
        // 打开菜单这一刻先同步清掉过期的「正在打开…」，再异步拉状态。
        if lastAction == Self.openingDesktopMessage, isDesktopRunning() {
            lastAction = nil
            rebuild()
        }
        refresh()
    }

    private func refresh() {
        if refreshing {
            return
        }
        refreshing = true

        DispatchQueue.global(qos: .utility).async {
            let result = CtlClient.run(["status", "--json"])
            DispatchQueue.main.async {
                self.refreshing = false
                self.apply(result)
                // 桌面端起来后清掉「正在打开界面…」，否则会一直挂在菜单里。
                // 看进程是否在跑，而不是看 Process 是否退出（桌面端本来就长期运行）。
                if self.lastAction == Self.openingDesktopMessage, self.isDesktopRunning() {
                    self.lastAction = nil
                }
                self.rebuild()
            }
        }
    }

    private func apply(_ result: CtlOutput) {
        guard result.code == 0,
              let data = result.stdout.data(using: .utf8),
              let decoded = try? JSONDecoder().decode(DaemonStatus.self, from: data) else {
            status = nil
            // 退出码 2 = 没在跑，这是正常状态，不是错误
            statusError = result.code == 2 ? nil : result.message
            return
        }

        status = decoded
        statusError = nil
    }

    // MARK: - 菜单

    private func rebuild() {
        guard let menu = statusItem.menu else { return }
        menu.removeAllItems()

        if status != nil {
            addText("筱 运行中 · v\(status!.version) · \(Self.duration(status!.uptimeSeconds))")
        } else {
            addText("筱 未运行")
        }

        if let error = statusError {
            addText("状态获取失败：\(error)")
        }

        if let action = lastAction {
            addText(action)
        }

        menu.addItem(.separator())
        addAction("打开界面", #selector(openDesktop))

        if let status = status, !status.lanes.isEmpty {
            menu.addItem(.separator())
            for lane in status.lanes {
                let mark = lane.connected ? "●" : "○"
                var title = "\(mark) \(Self.laneLabel(lane))"
                if let error = lane.lastError, !error.isEmpty {
                    title += " — \(error)"
                }
                addText(title)
            }
        }

        menu.addItem(.separator())
        addAction("重载配置", #selector(reloadConfig))
        addAction("发送测试通知", #selector(testNotify))
        addAction("打开日志", #selector(openLog))

        menu.addItem(.separator())
        if status == nil {
            addAction("启动 daemon", #selector(startDaemon))
        } else {
            addAction("重启 daemon", #selector(restartDaemon))
            addAction("停止 daemon", #selector(stopDaemon))
        }

        menu.addItem(.separator())
        addAction("退出菜单栏（daemon 继续运行）", #selector(quit))

        statusItem.button?.appearsDisabled = status == nil
        statusItem.button?.toolTip = status == nil ? "筱未运行" : "筱运行中"
    }

    private func addText(_ text: String) {
        let item = NSMenuItem(title: text, action: nil, keyEquivalent: "")
        item.isEnabled = false
        statusItem.menu?.addItem(item)
    }

    private func addAction(_ title: String, _ selector: Selector) {
        let item = NSMenuItem(title: title, action: selector, keyEquivalent: "")
        item.target = self
        statusItem.menu?.addItem(item)
    }

    // MARK: - 动作

    /// 桌面端是同一个 bundle 的主可执行文件（Contents/MacOS/shoyee-desktop），按需启动。
    /// 已在运行就激活窗口，不重复起进程。
    private static let openingDesktopMessage = "正在打开界面…"

    private func desktopExecutableURL() -> URL {
        Bundle.main.bundleURL.appendingPathComponent("Contents/MacOS/shoyee-desktop")
    }

    private func desktopApplication() -> NSRunningApplication? {
        let url = desktopExecutableURL()
        return NSWorkspace.shared.runningApplications.first {
            $0.executableURL?.standardizedFileURL == url.standardizedFileURL
        }
    }

    private func isDesktopRunning() -> Bool {
        desktopApplication() != nil
    }

    @objc private func openDesktop() {
        let url = desktopExecutableURL()
        guard FileManager.default.isExecutableFile(atPath: url.path) else {
            lastAction = "找不到桌面端：\(url.path)"
            rebuild()
            return
        }

        if let running = desktopApplication() {
            running.activate(options: [.activateAllWindows])
            lastAction = nil
            rebuild()
            return
        }

        // 屏幕睡着时 Avalonia.Native 的 RenderTimer 会以 -6661 起不来：先唤醒屏幕再拉界面。
        let wake = Process()
        wake.executableURL = URL(fileURLWithPath: "/usr/bin/caffeinate")
        wake.arguments = ["-u", "-t", "3"]
        try? wake.run()
        Thread.sleep(forTimeInterval: 1.0)

        let process = Process()
        process.executableURL = url
        do {
            try process.run()
            lastAction = Self.openingDesktopMessage
        } catch {
            lastAction = "打开界面失败：\(error.localizedDescription)"
        }
        rebuild()
    }

    @objc private func startDaemon() {
        perform(["start"], success: "daemon 已启动")
    }

    @objc private func stopDaemon() {
        perform(["stop"], success: "daemon 已停止")
    }

    @objc private func restartDaemon() {
        perform(["restart"], success: "daemon 已重启")
    }

    @objc private func reloadConfig() {
        perform(["reload"], success: "配置已重载")
    }

    @objc private func testNotify() {
        perform(["notify"], success: "测试通知已发送")
    }

    @objc private func openLog() {
        let manager = FileManager.default
        if manager.fileExists(atPath: AppPaths.logFile.path) {
            // 超大日志交给默认编辑器会卡死整机（轮转上线前留下的旧文件仍可能很大）。
            // 超过 20MiB 只打开目录并提示，让用户自己挑备份或 tail。
            let attrs = try? manager.attributesOfItem(atPath: AppPaths.logFile.path)
            let size = (attrs?[.size] as? NSNumber)?.int64Value
            if let size, size > 20 * 1024 * 1024 {
                NSWorkspace.shared.open(AppPaths.logDirectory)
                lastAction = "日志过大（\(size / 1024 / 1024) MiB），已打开目录"
                rebuild()
                return
            }
            NSWorkspace.shared.open(AppPaths.logFile)
            return
        }

        statusItem.menu?.cancelTracking()
        if manager.fileExists(atPath: AppPaths.logDirectory.path) {
            NSWorkspace.shared.open(AppPaths.logDirectory)
        } else {
            lastAction = "还没有日志：\(AppPaths.logFile.path)"
            rebuild()
        }
    }

    @objc private func quit() {
        userQuit = true
        NSApplication.shared.terminate(nil)
    }

    private func perform(_ arguments: [String], success: String) {
        lastAction = "正在执行…"
        rebuild()

        DispatchQueue.global(qos: .userInitiated).async {
            let result = CtlClient.run(arguments)
            DispatchQueue.main.async {
                if result.ok {
                    self.lastAction = "\(success)（\(Self.now())）"
                } else {
                    self.lastAction = "失败：\(result.message)"
                }
                self.refresh()
            }
        }
    }

    // MARK: - 格式

    /// 渠道 + 模式，不拼角色名（与桌面端 lane 展示保持一致）。
    private static func laneLabel(_ lane: LaneStatus) -> String {
        // 服务端用 camelCase 枚举（WeChat → weChat），这里统一按小写比较，避免落到 displayName。
        switch lane.channel.lowercased() {
        case "desktop":
            return "桌面"
        case "mattermost":
            return lane.mode == "roleplay" ? "Mattermost(角色)" : "Mattermost(工作)"
        case "wechat":
            return "微信(工作)"
        default:
            return lane.displayName ?? lane.id
        }
    }

    private static func duration(_ seconds: Int) -> String {
        if seconds >= 86_400 {
            return "\(seconds / 86_400) 天 \(seconds % 86_400 / 3_600) 小时"
        }
        if seconds >= 3_600 {
            return "\(seconds / 3_600) 小时 \(seconds % 3_600 / 60) 分"
        }
        if seconds >= 60 {
            return "\(seconds / 60) 分 \(seconds % 60) 秒"
        }
        return "\(seconds) 秒"
    }

    private static func now() -> String {
        let formatter = DateFormatter()
        formatter.dateFormat = "HH:mm:ss"
        return formatter.string(from: Date())
    }
}
