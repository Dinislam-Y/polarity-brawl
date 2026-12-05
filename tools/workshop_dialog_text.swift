import Cocoa
import ApplicationServices
import Foundation
// Set a named existing text field in one verified task-owned native dialog.
let a=CommandLine.arguments
guard a.count==5,let pid=Int32(a[1]),let app=NSRunningApplication(processIdentifier:pid),app.bundleIdentifier=="com.unity3d.UnityEditor5.x" else {exit(2)}
func attr(_ e:AXUIElement,_ k:String)->Any?{var v:CFTypeRef?;return AXUIElementCopyAttributeValue(e,k as CFString,&v) == .success ? v:nil}
func all(_ e:AXUIElement,_ d:Int=0)->[AXUIElement]{if d>12{return []};return [e]+(attr(e,kAXChildrenAttribute) as? [AXUIElement] ?? []).flatMap{all($0,d+1)}}
func text(_ e:AXUIElement)->String{[kAXTitleAttribute,kAXValueAttribute,kAXDescriptionAttribute].compactMap{attr(e,$0) as? String}.joined(separator:" | ")}
let windows=attr(AXUIElementCreateApplication(pid),kAXWindowsAttribute) as? [AXUIElement] ?? []
let candidates=windows.filter{all($0).map{text($0)}.joined(separator:"\n").contains(a[2])}
let fields=candidates.flatMap{all($0)}.filter{(attr($0,kAXRoleAttribute) as? String)==kAXTextFieldRole && (attr($0,kAXValueAttribute) as? String)==a[3]}
guard fields.count==1 else {fputs("Ambiguous or missing dialog/text field: \(fields.count)\n",stderr);exit(3)}
guard AXUIElementSetAttributeValue(fields[0],kAXValueAttribute as CFString,a[4] as CFString) == .success else {exit(4)}
guard (attr(fields[0],kAXValueAttribute) as? String)==a[4] else {exit(5)}
print("NATIVE_DIALOG_TEXT",pid,a[3],"->",a[4])
