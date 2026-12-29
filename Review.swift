import AppKit
import Darwin
import SwiftUI

@_silgen_name("fingerprint") func fingerprint(
  _ p: UnsafePointer<CChar>, _ home: UnsafePointer<CChar>, _ output: UnsafeMutablePointer<CChar>
) -> Int32
@_silgen_name("safeopen") func safeopen(_ p: UnsafePointer<CChar>) -> Int32
@_silgen_name("idlefile") func idlefile(_ p: UnsafePointer<CChar>) -> Int32
@_silgen_name("parentok") func parentok() -> Int32
let home = NSHomeDirectory()
let base = home + "/Library/Application Support/AtlasMCP/"
func send(_ message: String) { FileHandle.standardOutput.write(Data((message + "\n").utf8)) }
func end(_ message: String) -> Never {
  send(message)
  exit(0)
}
func escaped(_ text: String) -> String {
  text.unicodeScalars.map { scalar in
    if CharacterSet.controlCharacters.contains(scalar)
      || scalar.properties.generalCategory == .format || CharacterSet.newlines.contains(scalar)
      || scalar == "\\"
    {
      return String(format: "\\u{%04X}", scalar.value)
    }
    return String(scalar)
  }.joined()
}
struct Row: Codable, Identifiable {
  let id, path, stamp, keep, retained: String
  let logical, modified: Int64
  var cache: Int? = nil
  var size: String { ByteCountFormatter.string(fromByteCount: logical, countStyle: .file) }
  var url: URL { URL(fileURLWithPath: path) }
}
struct Plan: Codable {
  let job: String
  let expires: Int64
  let rows: [Row]
  let excluded: [String]
}
struct Record: Codable {
  let id, status: String
  let bytes: Int64
  let source: String
  let destination: String?
}
@_silgen_name("cachekind") func cachekind(_ p: UnsafePointer<CChar>, _ home: UnsafePointer<CChar>)
  -> Int32
func valid(_ p: String, _ stamp: String, cache: Int = 0) -> Bool {
  let url = URL(fileURLWithPath: p)
  guard
    cache == 0
      ? ([home + "/Downloads", home + "/Atlas Review Test"].contains(
        url.deletingLastPathComponent().path)
        && [
          "txt", "zip", "jpg", "jpeg", "png", "mp4", "mov", "pdf", "dmg", "tar", "gz", "webp",
          "wav",
          "mp3",
        ].contains(url.pathExtension.lowercased()))
      : (cache == Int(cachekind(p, home)) && (cache == 1 || cache == 2)),
    !url.lastPathComponent.hasPrefix("."), !p.utf8.contains(0),
    let values = try? url.resourceValues(forKeys: [
      .isUbiquitousItemKey, .isRegularFileKey, .isPackageKey, .volumeIsLocalKey,
      .volumeUUIDStringKey, .isUserImmutableKey,
    ]),
    values.isUbiquitousItem != true, values.isRegularFile == true, values.isPackage != true,
    values.volumeIsLocal == true, values.volumeUUIDString != nil, values.isUserImmutable != true
  else { return false }
  var b = [CChar](repeating: 0, count: 512)
  return fingerprint(p, home, &b) == 1 && String(cString: b) == stamp
}
func current(_ r: Row) -> Bool {
  let kind = r.cache ?? 0
  guard valid(r.path, r.stamp, cache: kind) else { return false }
  if kind == 0 { return valid(r.keep, r.retained) }
  return r.keep.isEmpty
    && (kind != 1
      || NSRunningApplication.runningApplications(withBundleIdentifier: "com.google.Chrome").isEmpty)
}
func check(_ r: Row, action: () -> Bool = { true }) -> Bool {
  guard idlefile(r.path) == 1, r.path != r.keep, current(r)
  else { return false }
  if (r.cache ?? 0) != 0 {
    let fd = safeopen(r.path)
    guard fd >= 0 else { return false }
    defer { close(fd) }
    return flock(fd, LOCK_EX | LOCK_NB) == 0 && current(r) && action()
  }
  let a = safeopen(r.path)
  let b = safeopen(r.keep)
  defer {
    if a >= 0 { close(a) }
    if b >= 0 { close(b) }
  }
  guard a >= 0, b >= 0, flock(a, LOCK_EX | LOCK_NB) == 0, flock(b, LOCK_SH | LOCK_NB) == 0 else {
    return false
  }
  var x = [UInt8](repeating: 0, count: 131072)
  var y = x
  var total: Int64 = 0
  while true {
    let n = read(a, &x, 131072)
    guard n >= 0, n == read(b, &y, 131072), x.prefix(n).elementsEqual(y.prefix(n)) else {
      return false
    }
    if n == 0 { break }
    total += Int64(n)
  }
  return total == r.logical && valid(r.path, r.stamp) && valid(r.keep, r.retained) && action()
}
func connected() -> Bool {
  var f = pollfd(fd: 0, events: Int16(POLLIN), revents: 0)
  return poll(&f, 1, 0) == 0
}
func selection(_ rows: [Row], _ ids: Set<String>) -> [Row] { rows.filter { ids.contains($0.id) } }
func batch(_ rows: [Row], alive: () -> Bool, validate: (Row) -> Bool, move: (Row) -> Bool) -> String
{
  guard alive(), !rows.isEmpty, Set(rows.map { $0.id }).count == rows.count,
    Set(rows.map { $0.path }).isDisjoint(with: Set(rows.map { $0.keep })), rows.allSatisfy(validate)
  else { return "failed" }
  var moved = 0
  for r in rows {
    guard alive(), move(r) else { return moved == 0 ? "failed" : "partial" }
    moved += 1
  }
  return "completed"
}
#if !TEST
  let plan: Plan = {
    guard parentok() == 1, !isattyCheck(), let text = readLine(),
      let data = text.data(using: .utf8), let p = try? JSONDecoder().decode(Plan.self, from: data),
      p.job.range(of: "^[a-f0-9]{32}$", options: .regularExpression) != nil, !p.rows.isEmpty,
      p.rows.count <= 100, p.expires <= time(nil) + 600
    else { exit(1) }
    return p
  }()
  func isattyCheck() -> Bool { isatty(0) != 0 || getppid() <= 1 }
  let journal: FileHandle = {
    let fd = open(base + plan.job + ".jsonl", O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW_ANY, 0o600)
    guard fd >= 0 else { end("failed") }
    return FileHandle(fileDescriptor: fd, closeOnDealloc: true)
  }()
  func record(_ r: Row, _ status: String, _ dest: String? = nil) {
    do {
      var data = try JSONEncoder().encode(
        Record(id: r.id, status: status, bytes: r.logical, source: r.path, destination: dest))
      data.append(10)
      try journal.write(contentsOf: data)
      try journal.synchronize()
    } catch { end("failed") }
  }
  func live() -> Bool { connected() && time(nil) < plan.expires && getppid() > 1 }
  func execute(_ rows: [Row]) {
    let outcome = batch(rows, alive: live, validate: { check($0) }) { r in
      var attempted = false
      let ok = check(r) {
        guard live(),
          let trash = try? FileManager.default.url(
            for: .trashDirectory, in: .userDomainMask, appropriateFor: r.url, create: false),
          FileManager.default.isWritableFile(atPath: trash.path)
        else { return false }
        send("check")
        guard readLine() == plan.job, live(), current(r)
        else { return false }
        record(r, "uncertain")
        guard live(), idlefile(r.path) == 1, current(r)
        else { return false }
        attempted = true
        var result: NSURL?
        do {
          try FileManager.default.trashItem(at: r.url, resultingItemURL: &result)
          guard let dest = result?.absoluteString else { return false }
          record(r, "moved", dest)
          return true
        } catch {
          if current(r) { record(r, "failed") }
          return false
        }
      }
      if !ok && !attempted { record(r, "skipped") }
      return ok
    }
    end(outcome)
  }
  struct ReviewView: View {
    @State var selected = Set<String>()
    @State var query = ""
    @State var final = false
    @State var busy = false
    @State var sort = [KeyPathComparator(\Row.path)]
    var chosen: [Row] { selection(plan.rows, selected) }
    var visible: [Row] {
      (final
        ? chosen
        : plan.rows.filter {
          query.isEmpty || escaped($0.path).localizedCaseInsensitiveContains(query)
        }).sorted(using: sort)
    }
    var body: some View {
      VStack(alignment: .leading, spacing: 14) {
        Text(final ? "2 of 2 • Confirm files for the Bin" : "1 of 2 • Review files for the Bin")
          .font(
            .title.bold())
        Text(
          "Close apps using these files. Removing a path can break references. Moving files to the Bin generally frees no space until you empty it. Atlas never empties the Bin."
        )
        if !final {
          Text("Check the boxes on the left, then click Review selection at the bottom right.")
            .font(.headline)
        } else {
          Text("Check every path below. Only the red button moves files.").font(.headline)
        }
        if !final { TextField("Filter by path", text: $query).textFieldStyle(.roundedBorder) }
        Table(visible, sortOrder: $sort) {
          TableColumn("Include") { r in
            if final {
              Image(systemName: "checkmark")
            } else {
              Toggle(
                "Include " + escaped(r.path),
                isOn: Binding(
                  get: { selected.contains(r.id) },
                  set: { if $0 { selected.insert(r.id) } else { selected.remove(r.id) } })
              ).toggleStyle(.checkbox).labelsHidden().controlSize(.large)
            }
          }.width(72)
          TableColumn("File and reason", value: \.path) { r in
            VStack(alignment: .leading) {
              Text(escaped(r.path)).environment(\.layoutDirection, .leftToRight).textSelection(
                .enabled
              ).help(escaped(r.path))
              Text(
                (r.cache ?? 0) == 0
                  ? "Keep • " + escaped(r.keep)
                  : (r.cache == 1
                    ? "Chrome cache • Quit Chrome first. Pages may reload."
                    : "pip download cache • Stop pip. Packages may download again.")
              ).foregroundStyle(.secondary).textSelection(.enabled)
                .help(escaped(r.keep))
            }.lineLimit(nil).fixedSize(horizontal: false, vertical: true)
          }
          TableColumn("Size", value: \.logical) { r in Text(r.size) }.width(85)
          TableColumn("Modified", value: \.modified) { r in
            Text(Date(timeIntervalSince1970: Double(r.modified)), style: .date).help(
              Date(timeIntervalSince1970: Double(r.modified)).description)
          }.width(115)
          TableColumn("Volume") { r in
            Text((try? r.url.resourceValues(forKeys: [.volumeNameKey]).volumeName) ?? "Local")
          }.width(110)
          TableColumn("Finder") { r in
            Button("Reveal") { NSWorkspace.shared.activateFileViewerSelecting([r.url]) }
          }.width(65)
        }
        if !plan.excluded.isEmpty {
          DisclosureGroup("Excluded (\(plan.excluded.count))") {
            ScrollView { Text(plan.excluded.joined(separator: "\n")) }.frame(maxHeight: 80)
          }
        }
        Text(
          "\(chosen.count) selected • \(chosen.reduce(Int64(0)){$0+$1.logical}) bytes • Verified duplicates or supported cache entries"
        ).bold()
        HStack {
          Button("Cancel") {
            send("cancel_button")
            end("cancelled")
          }.keyboardShortcut(.cancelAction)
          if final {
            Button("Back") {
              send("back")
              final = false
            }
          } else {
            Button("Clear selection") { selected.removeAll() }
          }
          Spacer()
          if busy { ProgressView().controlSize(.small) }
          if final {
            Button(
              "Move \(chosen.count) selected \(chosen.count==1 ? "file":"files") to Bin",
              role: .destructive
            ) {
              guard !busy else { return }
              send("final_click")
              busy = true
              let rows = chosen
              DispatchQueue.global().async { execute(rows) }
            }.buttonStyle(.borderedProminent).tint(.red).disabled(chosen.isEmpty)
          } else {
            Button("Review selection") {
              send("checking_selection")
              busy = true
              let rows = chosen
              DispatchQueue.global().async {
                guard live(), rows.allSatisfy({ check($0) }) else { end("failed") }
                DispatchQueue.main.async {
                  send("final_view")
                  final = true
                  busy = false
                }
              }
            }.buttonStyle(.borderedProminent).controlSize(.large).disabled(chosen.isEmpty)
          }
        }
      }.onChange(of: selected) { _, ids in
        send(ids.isEmpty ? "selection_view" : "files_checked")
      }.padding(24).frame(minWidth: 980, minHeight: 510).disabled(busy)
    }
  }
  class Delegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    var window: NSWindow!
    func applicationDidFinishLaunching(_ notification: Notification) {
      for r in plan.rows { record(r, "untouched") }
      window = NSWindow(
        contentRect: NSRect(x: 0, y: 0, width: 1060, height: 580),
        styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
      window.delegate = self
      window.title = "Atlas • Local Bin Review"
      window.contentView = NSHostingView(rootView: ReviewView())
      window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
      window.level = .floating
      window.center()
      window.makeKeyAndOrderFront(nil)
      NSApp.activate(ignoringOtherApps: true)
      window.orderFrontRegardless()
      DispatchQueue.main.asyncAfter(deadline: .now() + 0.45) { [self] in
        NSRunningApplication.current.activate(options: [])
        window.makeKeyAndOrderFront(nil)
        window.orderFrontRegardless()
      }
      DispatchQueue.main.asyncAfter(deadline: .now() + 1.1) { [self] in
        guard window.isVisible else { end("failed") }
        send("reviewing")
        if window.isKeyWindow && NSApp.isActive && window.occlusionState.contains(.visible) {
          send("foreground")
        }
      }
      Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { _ in
        if time(nil) >= plan.expires { end("expired") }
        var f = pollfd(fd: 0, events: 0, revents: 0)
        if poll(&f, 1, 0) != 0 || getppid() <= 1 {
          send("disconnected")
          end("cancelled")
        }
        send("ping")
      }
    }
    func windowWillClose(_ notification: Notification) {
      send("window_closed")
      end("cancelled")
    }
  }
  @main struct AppMain {
    static func main() {
      let app = NSApplication.shared
      let delegate = Delegate()
      app.delegate = delegate
      app.setActivationPolicy(.regular)
      app.run()
    }
  }
#endif
