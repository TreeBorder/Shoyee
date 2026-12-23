#!/bin/bash
# 构建 Release 并把唯一的 App 安装到 /Applications/筱义.app。
# 用法：src/Shoyee.Menu/install-app.sh
#
# bundle 布局（一个 App，全部东西都装在里面）：
#   筱义.app/Contents/MacOS/shoyee-desktop          Avalonia 桌面端（CFBundleExecutable，按需启动）
#   筱义.app/Contents/MacOS/shoyee                  Swift 菜单栏（也是 --notify 入口）
#   筱义.app/Contents/MacOS/shoyee-ctl              菜单栏调用的轻量命令
#   筱义.app/Contents/Resources/daemon/             daemon 的完整构建输出（含 speech-stt）
#
# 只有一个登录项：com.shoyee.daemon（见 tools/install-launchd.sh）。菜单栏由 daemon 启动时拉起，
# 桌面端由菜单栏按需启动；桌面进程启动时把 activation policy 设成 regular，Dock 只在窗口打开时出现。
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
BUILD="$ROOT/src/Shoyee.Daemon/bin/Release/net11.0"
CTL_DIR="$ROOT/src/Shoyee.Ctl/bin/Release/net11.0"
CTL="$CTL_DIR/shoyee-ctl"
DESKTOP_TMP="$ROOT/src/Shoyee.Desktop/bin/Release/publish-osx"
APP="$BUILD/筱义.app"
DEST="/Applications/筱义.app"
OLD="/Applications/筱.app"
OLD_DESKTOP="/Applications/筱 桌面端.app"

dotnet build "$ROOT/src/Shoyee.Daemon/Shoyee.Daemon.csproj" -c Release
dotnet build "$ROOT/src/Shoyee.Ctl/Shoyee.Ctl.csproj" -c Release
rm -rf "$DESKTOP_TMP"
dotnet publish "$ROOT/src/Shoyee.Desktop/Shoyee.Desktop.csproj" \
    -c Release -r osx-arm64 --self-contained false -o "$DESKTOP_TMP"

if [ ! -f "$CTL" ]; then
    echo "构建后没有找到 $CTL" >&2
    exit 1
fi

# 先重建 bundle 外壳（Swift 菜单栏 + ctl）
bash "$ROOT/src/Shoyee.Menu/build-app.sh" "$BUILD" "$CTL_DIR"

if [ ! -d "$APP" ]; then
    echo "构建后没有找到 $APP" >&2
    exit 1
fi

# daemon 的完整构建输出进 bundle（apphost 需要同目录的 dll / runtimeconfig / 模板 / speech-stt）
mkdir -p "$APP/Contents/Resources/daemon"
ditto "$BUILD" "$APP/Contents/Resources/daemon"
# 构建输出里还带着它自己生成的 App，别让它递归进 bundle
rm -rf "$APP/Contents/Resources/daemon/筱义.app" "$APP/Contents/Resources/daemon/筱.app"

# 系统设置「后台项目」显示的是 bundle 显示名；可执行文件仍统一小写，避免进程名难看。
mv "$APP/Contents/Resources/daemon/Shoyee.Daemon" "$APP/Contents/Resources/daemon/shoyee-daemon"

# 桌面端 = 同一个 bundle 的主可执行文件：发布文件直接铺在 Contents/MacOS，
# 这样 LaunchServices 认的是 筱义.app（显示名 + 图标 + Dock 身份），不是裸可执行文件。
ditto "$DESKTOP_TMP"/ "$APP/Contents/MacOS"/
find "$APP/Contents/MacOS" -name '*.pdb' -delete
mv "$APP/Contents/MacOS/Shoyee.Desktop" "$APP/Contents/MacOS/shoyee-desktop"

# 上面复制 daemon/desktop 会让 build-app 的签名失效；整包再签一次。
#
# 两张证书分开用：
#   Shoyee App Local Dev    → 整个 bundle（桌面端、菜单栏、ctl），决定 LaunchServices/通知归属
#   Shoyee Daemon Local Dev → Contents/Resources/daemon/shoyee-daemon，单独给一个稳定标识
# 两张都要在「钥匙串访问」里设成「始终信任」，否则 security find-identity 不认，会退到 ad-hoc。
#
# 先签 daemon 再签整包：--deep 不进 Contents/Resources，不会覆盖 daemon 自己的签名；
# 反过来先签整包再改 daemon，会破坏外层 CodeResources 封条。
pick_identity() {   # $1 = 环境变量名，$2 = 证书名
    local env_value="${!1:-}"
    if [ -n "$env_value" ]; then
        echo "$env_value"
        return
    fi
    local found
    found="$(security find-identity -v -p codesigning 2>/dev/null \
        | sed -n "s/.*\"\\($2\\)\".*/\\1/p" | head -n 1)"
    if [ -z "$found" ] && security find-certificate -c "$2" >/dev/null 2>&1; then
        echo "警告：证书「$2」在钥匙串里但未被信任，签名退回 ad-hoc（钥匙串访问 → 该证书 → 信任 → 始终信任）" >&2
    fi
    echo "$found"
}

APP_IDENTITY="$(pick_identity SHOYEE_CODESIGN_IDENTITY "Shoyee App Local Dev")"
if [ -z "$APP_IDENTITY" ]; then
    APP_IDENTITY="$(security find-identity -v -p codesigning 2>/dev/null \
        | sed -n 's/.*"\(Apple Development:[^"]*\)".*/\1/p' | head -n 1)"
fi
DAEMON_IDENTITY="$(pick_identity SHOYEE_DAEMON_CODESIGN_IDENTITY "Shoyee Daemon Local Dev")"

if [ -n "$DAEMON_IDENTITY" ]; then
    codesign --force --sign "$DAEMON_IDENTITY" --identifier com.shoyee.daemon \
        "$APP/Contents/Resources/daemon/shoyee-daemon"
fi

if [ -n "$APP_IDENTITY" ]; then
    codesign --force --deep --sign "$APP_IDENTITY" "$APP"
else
    codesign --force --deep --sign - "$APP"
fi

# 旧版本先挪到废纸篓（旧 Secretary 的 筱义.app、旧的 筱.app 与「筱 桌面端.app」）
mkdir -p "$HOME/.Trash"
for stale in "$DEST" "$OLD" "$OLD_DESKTOP"; do
    if [ -d "$stale" ]; then
        mv "$stale" "$HOME/.Trash/$(basename "$stale")-$(date +%Y%m%d%H%M%S)" 2>/dev/null || true
    fi
done

ditto "$APP" "$DEST"

/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "$DEST"

# 装完必须重启 daemon：launchd 里的进程不会因为磁盘上的文件被换掉而换代码，
# 不清一次就会出现「跑的是旧构建」——旧进程的签名与刚授权的 TCC 对不上（全盘访问授了也没用），
# 菜单栏也还是旧包里的那个，甚至因为旧二进制被覆盖而直接退出且不再拉起。
if launchctl print "gui/$(id -u)/com.shoyee.daemon" >/dev/null 2>&1; then
    launchctl kickstart -k "gui/$(id -u)/com.shoyee.daemon"
    echo "已重启 com.shoyee.daemon"
fi
echo "已安装：${DEST}（bundle id com.shoyee.app，显示名 筱义）"
