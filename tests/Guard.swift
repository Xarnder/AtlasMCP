import Foundation

@main struct Test {
  static func main() throws {
    let folder = URL(fileURLWithPath: home + "/Atlas Review Test")
    let a = folder.appendingPathComponent(UUID().uuidString + ".txt")
    let b = folder.appendingPathComponent(UUID().uuidString + ".txt")
    let data = Data("Atlas guard test".utf8)
    try data.write(to: a, options: .withoutOverwriting)
    defer { try? FileManager.default.removeItem(at: a) }
    try data.write(to: b, options: .withoutOverwriting)
    defer { try? FileManager.default.removeItem(at: b) }
    func stamp(_ path: String) -> String {
      var buf = [CChar](repeating: 0, count: 512)
      precondition(fingerprint(path, home, &buf) == 1)
      return String(cString: buf)
    }
    let row = Row(id: "test", path: a.path, stamp: stamp(a.path), keep: b.path,
                  retained: stamp(b.path), logical: Int64(data.count), modified: 0)
    precondition(check(row))
    precondition(!valid(a.path, "forged"))
    precondition(!valid(a.path, "00000000-0000-0000-0000-000000000000" + row.stamp.dropFirst(36)))
    let handle = try FileHandle(forReadingFrom: a)
    precondition(flock(handle.fileDescriptor,LOCK_EX|LOCK_NB)==0)
    precondition(!check(row))
    try handle.close()
    try Data("replacement".utf8).write(to:b)
    precondition(!check(row))
    print("Volume identity, lock and changed retained copy checks passed")
  }
}
