using System.Diagnostics;

namespace Shoyee.Desktop.ViewModels.Items;

/// <summary>
/// 调用 macOS 系统分享面板（<c>NSSharingServicePicker</c>，含隔空投送、信息、邮件、备忘录等）。
///
/// 和 <see cref="LocalFilePreview"/> 一样走 <c>osascript</c> 的 JXA，不额外发布原生二进制：
/// JXA 里注册一个 2×2 的透明锚点窗口，把系统分享面板弹在鼠标位置。仅 macOS 可用。
/// </summary>
public static class LocalFileSharing
{
    /// <summary>当前平台是否支持系统分享（仅 macOS）。</summary>
    public static bool IsSupported => OperatingSystem.IsMacOS();

    /// <summary>该路径能否分享（支持系统分享且文件 / 目录存在）。</summary>
    /// <param name="path">本地路径。</param>
    public static bool CanShare(string? path)
        => IsSupported && LocalFilePreview.CanPreview(path);

    /// <summary>弹出系统分享面板；失败静默，返回是否成功启动。</summary>
    /// <param name="path">本地绝对路径。</param>
    public static bool Share(string? path)
    {
        if (!CanShare(path))
        {
            return false;
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("osascript") { UseShellExecute = false },
            };
            process.StartInfo.ArgumentList.Add("-l");
            process.StartInfo.ArgumentList.Add("JavaScript");
            process.StartInfo.ArgumentList.Add("-e");
            process.StartInfo.ArgumentList.Add(ShareScript);
            process.StartInfo.ArgumentList.Add(Path.GetFullPath(path!));
            process.Start();
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// JXA 分享面板：第一个命令行参数是要分享的绝对路径（由 <see cref="Share"/> 传入，不做字符串拼接）。
    /// 选中服务后 1 秒退出；用户点空白收起面板（不会回调 delegate）时靠窗口数变化兜底；
    /// 最后的 25 秒上限保证不留常驻 osascript。
    /// </summary>
    private const string ShareScript = """
        ObjC.import('AppKit');

        function run(argv) {
          if (!argv || argv.length === 0) return 'no path';

          const app = $.NSApplication.sharedApplication;
          app.setActivationPolicy(1);
          app.activateIgnoringOtherApps(true);

          const url = $.NSURL.fileURLWithPath($(argv[0]));
          const items = $.NSArray.arrayWithObject(url);

          let finished = false;
          function quit() {
            if (finished) return;
            finished = true;
            app.terminate(null);
          }

          ObjC.registerSubclass({
            name: 'ShoyeeSharePickerDelegate',
            superclass: 'NSObject',
            protocols: ['NSSharingServicePickerDelegate'],
            methods: {
              'sharingServicePicker:didChooseSharingService:': {
                types: ['void', ['id', 'id']],
                implementation: function (picker, service) {
                  $.NSTimer.scheduledTimerWithTimeIntervalRepeatsBlock(1.0, false, function () { quit(); });
                }
              }
            }
          });

          const mouse = $.NSEvent.mouseLocation;
          const frame = $.NSMakeRect(mouse.x - 1, mouse.y - 1, 2, 2);
          const window = $.NSWindow.alloc.initWithContentRectStyleMaskBackingDefer(frame, 0, 2, false);
          window.setOpaque(false);
          window.setBackgroundColor($.NSColor.clearColor);
          window.setAlphaValue(0.01);
          window.setLevel($.NSFloatingWindowLevel);
          const view = $.NSView.alloc.initWithFrame($.NSMakeRect(0, 0, 2, 2));
          window.setContentView(view);
          window.makeKeyAndOrderFront(null);

          const picker = $.NSSharingServicePicker.alloc.initWithItems(items);
          const delegate = $.ShoyeeSharePickerDelegate.alloc.init;
          picker.setDelegate(delegate);
          picker.showRelativeToRectOfViewPreferredEdge($.NSMakeRect(0, 0, 2, 2), view, 1);

          globalThis.__shoyeeShare = { window: window, picker: picker, delegate: delegate };

          let sawPopover = false;
          let ticks = 0;
          $.NSTimer.scheduledTimerWithTimeIntervalRepeatsBlock(0.5, true, function () {
            ticks++;
            if (app.windows.count > 1) {
              sawPopover = true;
            } else if (sawPopover && ticks > 3) {
              quit();
            }

            if (ticks > 50) quit();
          });

          app.run;
          return 'closed';
        }
        """;
}
