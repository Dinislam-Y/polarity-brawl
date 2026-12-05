import Cocoa
import ApplicationServices
import Foundation
let args=CommandLine.arguments
guard args.count>=3,let pid=Int32(args[1]),let app=NSRunningApplication(processIdentifier:pid),app.bundleIdentifier=="com.unity3d.UnityEditor5.x" else { fputs("Expected a specific live Unity PID\n",stderr);exit(2) }
func attr(_ e:AXUIElement,_ key:String)->Any? { var result:CFTypeRef?;if AXUIElementCopyAttributeValue(e,key as CFString,&result) != .success{return nil};return result }
func children(_ e:AXUIElement)->[AXUIElement] { attr(e,kAXChildrenAttribute) as? [AXUIElement] ?? [] }
func text(_ e:AXUIElement)->String { [kAXTitleAttribute,kAXValueAttribute,kAXDescriptionAttribute].compactMap{attr(e,$0) as? String}.joined(separator:" | ") }
func flatten(_ e:AXUIElement,_ depth:Int=0)->[AXUIElement] { if depth>10{return []};return [e]+children(e).flatMap{flatten($0,depth+1)} }
let root=AXUIElementCreateApplication(pid)
let windows=attr(root,kAXWindowsAttribute) as? [AXUIElement] ?? []
if args[2]=="inspect" {
    let output=windows.map{window in flatten(window).map{e in ["role":attr(e,kAXRoleAttribute) as? String ?? "", "text":text(e)]}}
    let data=try JSONSerialization.data(withJSONObject:output,options:[.prettyPrinted,.sortedKeys]);print(String(data:data,encoding:.utf8)!)
} else if args[2]=="press"&&args.count>=5 {
    let required=args[3],button=args[4]
    let candidates=windows.filter{flatten($0).map{text($0)}.joined(separator:"\n").contains(required)}
    let buttons=candidates.flatMap{flatten($0)}.filter{(attr($0,kAXRoleAttribute) as? String)==kAXButtonRole && (attr($0,kAXTitleAttribute) as? String)==button}
    guard buttons.count==1 else {fputs("Refused ambiguous/missing named button or expected dialog context: \(buttons.count)\n",stderr);exit(3)}
    guard AXUIElementPerformAction(buttons[0],kAXPressAction as CFString) == .success else {exit(4)}
    print("NATIVE_AX_PRESS",pid,required,button)
} else {exit(2)}
