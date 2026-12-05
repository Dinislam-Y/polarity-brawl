import Cocoa
import CoreGraphics
import Foundation

// Native pointer/keyboard delivery to the selected Unity PID only; no game-state calls.
let a = CommandLine.arguments
guard a.count >= 3, let pid = Int32(a[1]), let app = NSRunningApplication(processIdentifier: pid), app.bundleIdentifier == "com.unity3d.UnityEditor5.x" else {
    fputs("Expected a live Unity Editor PID and mode\n", stderr); exit(2)
}
let mode = a[2]
let hardware = a.contains("--hardware")
guard CGPreflightPostEventAccess() else { fputs("Native input permission unavailable\n",stderr); exit(3) }
app.activate(options: [])
Thread.sleep(forTimeInterval: 0.3)
func mouse(_ type: CGEventType, _ p: CGPoint, _ dx: Double = 0, _ dy: Double = 0) {
    guard let e = CGEvent(mouseEventSource: nil, mouseType: type, mouseCursorPosition: p, mouseButton: .left) else { exit(4) }
    e.setIntegerValueField(.mouseEventDeltaX, value: Int64(dx.rounded()))
    e.setIntegerValueField(.mouseEventDeltaY, value: Int64(dy.rounded()))
    if hardware {
        guard NSWorkspace.shared.frontmostApplication?.processIdentifier == pid else { fputs("Focus changed: input aborted\n",stderr); exit(5) }
        CGWarpMouseCursorPosition(p)
        e.post(tap: .cghidEventTap)
    } else { e.postToPid(pid) }
}
func number(_ i: Int) -> Double { guard i < a.count, let n = Double(a[i]), n.isFinite else { exit(2) }; return n }
if mode == "click" || mode == "drag" || mode == "move" {
    let p = CGPoint(x: number(3), y: number(4))
    mouse(.mouseMoved,p); Thread.sleep(forTimeInterval: 0.25)
    if mode != "move" { mouse(.leftMouseDown,p); Thread.sleep(forTimeInterval: 0.2) }
    if mode == "drag" {
        let dx = number(5), dy = number(6)
        for i in 1...30 {
            mouse(.leftMouseDragged,CGPoint(x:p.x+dx*Double(i)/30,y:p.y+dy*Double(i)/30),dx/30,dy/30)
            Thread.sleep(forTimeInterval: 0.04)
        }
        mouse(.leftMouseUp,CGPoint(x:p.x+dx,y:p.y+dy))
    } else if mode == "click" { mouse(.leftMouseUp,p) }
} else if mode == "key" {
    let code = CGKeyCode(number(3)), duration = a.count > 4 ? number(4) : 0.15
    guard let down = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true),
          let up = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: false) else { exit(4) }
    down.postToPid(pid); Thread.sleep(forTimeInterval: duration); up.postToPid(pid)
} else { fputs("Unknown input mode\n",stderr); exit(2) }
Thread.sleep(forTimeInterval: 0.3)
print("NATIVE_INPUT",pid,mode,Date().timeIntervalSince1970)
