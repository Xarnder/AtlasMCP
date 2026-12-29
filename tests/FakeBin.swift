import Foundation

@main struct Tests {
  static func main() {
    func row(_ path: String, _ keep: String = "keep") -> Row {
      Row(id: path, path: path, stamp: "", keep: keep, retained: "", logical: 1, modified: 0)
    }
    let a = row("a")
    let b = row("b")
    let c = row("c")
    let frozen = selection([a, b, c], ["a", "c"])
    precondition(frozen.map { $0.path } == ["a", "c"])
    var calls = [String]()
    func run(_ rows: [Row], _ alive: Bool = true, _ changed: String = "", _ fail: String = "")
      -> String
    {
      calls = []
      return batch(
        rows, alive: { alive }, validate: { $0.path != changed },
        move: { r in
          if r.path == fail { return false }
          calls.append(r.path)
          return true
        })
    }
    precondition(run([]) == "failed")
    precondition(run([a, a]) == "failed")
    precondition(run([a, row("keep")]) == "failed")
    precondition(run(frozen, false) == "failed" && calls.isEmpty)
    precondition(run(frozen, true, "c") == "failed" && calls.isEmpty)
    precondition(run(frozen, true, "", "a") == "failed" && calls.isEmpty)
    precondition(run(frozen, true, "", "c") == "partial" && calls == ["a"])
    precondition(run(frozen) == "completed" && calls == ["a", "c"])
    var live = true
    precondition(
      batch(
        frozen, alive: { live }, validate: { _ in true },
        move: { _ in
          live = false
          return true
        }) == "partial")
    precondition(escaped("\u{202e}\n").contains("202E"))
    let dir = URL(fileURLWithPath: home + "/Atlas Review Test")
    let path = dir.appendingPathComponent(UUID().uuidString + ".txt")
    let other = dir.appendingPathComponent(UUID().uuidString + ".txt")
    let manager = FileManager.default
    if !manager.fileExists(atPath: dir.path) {
      try! manager.createDirectory(at: dir, withIntermediateDirectories: false)
    }
    try! Data("test".utf8).write(to: path, options: .withoutOverwriting)
    defer {
      try? manager.removeItem(at: path)
      try? manager.removeItem(at: other)
    }
    var buf = [CChar](repeating: 0, count: 512)
    precondition(fingerprint(path.path, home, &buf) == 1)
    let stamp = String(cString: buf)
    precondition(valid(path.path, stamp))
    try! Data("different".utf8).write(to: path)
    precondition(!valid(path.path, stamp))
    try! manager.moveItem(at: path, to: other)
    try! manager.createSymbolicLink(at: path, withDestinationURL: other)
    precondition(!valid(path.path, stamp))
    print("Fake Bin, control characters, change and symlink tests passed")
  }
}
