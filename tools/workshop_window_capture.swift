import Cocoa
import CoreGraphics
import Foundation
let args=CommandLine.arguments
guard args.count==4,let pid=Int32(args[1]),let app=NSRunningApplication(processIdentifier:pid),app.bundleIdentifier=="com.unity3d.UnityEditor5.x" else {exit(2)}
let title=args[2],path=args[3]
let allowedPrefix = ProcessInfo.processInfo.environment["PB_CAPTURE_ALLOWED_PREFIX"] ?? "artifacts/"
guard path.hasPrefix(allowedPrefix) || path.contains("/evidence/") else {exit(3)}
let windows=CGWindowListCopyWindowInfo([.optionOnScreenOnly,.excludeDesktopElements],kCGNullWindowID) as! [[String:Any]]
let selected=windows.filter{($0["kCGWindowOwnerPID"] as? Int)==Int(pid)&&($0["kCGWindowName"] as? String)==title&&($0["kCGWindowAlpha"] as? Double ?? 0)>0}
guard selected.count==1,let id=selected[0]["kCGWindowNumber"] as? Int else {fputs("Expected exactly one task window titled \(title), found \(selected.count)\n",stderr);exit(4)}
let process=Process();process.executableURL=URL(fileURLWithPath:"/usr/sbin/screencapture");process.arguments=["-x","-o","-l",String(id),path]
try process.run();process.waitUntilExit();print("NATIVE_WINDOW_CAPTURE",pid,title,id,path);exit(process.terminationStatus)
