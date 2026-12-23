// Prints the number of the window that the process with the given id shows, for `screencapture -l`.
import CoreGraphics
import Foundation

guard CommandLine.arguments.count == 2, let pid = Int(CommandLine.arguments[1]) else {
    FileHandle.standardError.write("usage: mac-window-id <process id>\n".data(using: .utf8)!)
    exit(64)
}

let shown = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
for window in shown {
    // Layer 0 holds ordinary windows; menus and the Dock are on others.
    guard window[kCGWindowOwnerPID as String] as? Int == pid,
          window[kCGWindowLayer as String] as? Int == 0,
          let number = window[kCGWindowNumber as String] as? Int else { continue }
    print(number)
    break
}
