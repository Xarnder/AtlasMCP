import AppKit
import Darwin
import Foundation

struct InstallError: LocalizedError {
  let message: String
  init(_ message: String) { self.message = message }
  var errorDescription: String? { message }
}

struct Installer {
  let home: URL
  let resources: URL
  let configDir: URL
  let fm = FileManager.default
  var root: URL { home.appendingPathComponent(".local/opt/atlas-mcp") }
  var launcher: URL { home.appendingPathComponent(".local/bin/atlas-mcp") }
  var app: URL { home.appendingPathComponent("Applications/Atlas for Codex.app") }
  var config: URL { configDir.appendingPathComponent("config.toml") }

  func run(_ path: String, _ args: [String], output: Bool = false) throws -> Data {
    let process = Process()
    let pipe = Pipe()
    process.executableURL = URL(fileURLWithPath: path)
    process.arguments = args
    process.standardInput = FileHandle.nullDevice
    process.standardOutput = output ? pipe : FileHandle.nullDevice
    process.standardError = FileHandle.nullDevice
    var env = ProcessInfo.processInfo.environment
    env["CODEX_HOME"] = configDir.path
    env["HOME"] = home.path
    process.environment = env
    try process.run()
    let result = output ? pipe.fileHandleForReading.readDataToEndOfFile() : Data()
    process.waitUntilExit()
    guard process.terminationStatus == 0 else {
      throw InstallError("The \((path as NSString).lastPathComponent) check failed.")
    }
    return result
  }

  func previous(_ link: URL) throws -> String? {
    if let target = try? fm.destinationOfSymbolicLink(atPath: link.path) {
      let url = URL(fileURLWithPath: target).standardizedFileURL
      guard url.deletingLastPathComponent().deletingLastPathComponent().path == root.path,
        url.lastPathComponent == link.lastPathComponent
      else { throw InstallError("An unrelated shortcut exists at " + link.path) }
      return target
    }
    guard !fm.fileExists(atPath: link.path) else {
      throw InstallError("An unrelated item exists at " + link.path)
    }
    return nil
  }

  func switchLink(_ link: URL, _ target: String?) throws {
    if let target {
      let temp = link.deletingLastPathComponent().appendingPathComponent(
        ".atlas-" + UUID().uuidString)
      try fm.createSymbolicLink(atPath: temp.path, withDestinationPath: target)
      guard rename(temp.path, link.path) == 0 else {
        try? fm.removeItem(at: temp)
        throw InstallError("Could not update " + link.path)
      }
    } else {
      try fm.removeItem(at: link)
    }
  }

  func install() throws {
    let oldLauncher = try previous(launcher)
    let oldApp = try previous(app)
    for dir in [root, launcher.deletingLastPathComponent(), app.deletingLastPathComponent()] {
      try fm.createDirectory(at: dir, withIntermediateDirectories: true)
    }
    let dest = root.appendingPathComponent("1.2.1-" + UUID().uuidString)
    try fm.createDirectory(at: dest, withIntermediateDirectories: false)
    var linked = false
    do {
      _ = try run(
        "/usr/bin/ditto",
        ["-x", "-k", resources.appendingPathComponent("Payload.zip").path, dest.path])
      for file in ["Atlas for Codex.app", "Atlas Review.app", "atlas-mcp", "libguard.dylib"] {
        _ = try run(
          "/usr/bin/codesign",
          ["--verify", "--strict", "--deep", dest.appendingPathComponent(file).path])
      }
      if let oldLauncher {
        try Data((oldLauncher + "\n").utf8).write(
          to: root.appendingPathComponent("previous"), options: .atomic)
      }
      guard try previous(launcher) == oldLauncher, try previous(app) == oldApp else {
        throw InstallError("Another install is in progress.")
      }
      try switchLink(launcher, dest.appendingPathComponent("atlas-mcp").path)
      linked = true
      try switchLink(app, dest.appendingPathComponent("Atlas for Codex.app").path)
    } catch {
      if linked { try switchLink(launcher, oldLauncher) }
      try? fm.removeItem(at: dest)
      throw error
    }
  }

  func connect() throws -> String {
    try fm.createDirectory(at: configDir, withIntermediateDirectories: true)
    guard (try? fm.destinationOfSymbolicLink(atPath: config.path)) == nil else {
      throw InstallError("Codex config is a symbolic link. Register the launcher manually.")
    }
    let existed = fm.fileExists(atPath: config.path)
    let original = existed ? try Data(contentsOf: config) : Data()
    guard let text = String(data: original, encoding: .utf8) else {
      throw InstallError("Cannot read the existing Codex config.")
    }
    let paths = [
      "/Applications/Codex.app/Contents/Resources/codex",
      "/Applications/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex",
      "/opt/homebrew/bin/codex", "/usr/local/bin/codex",
      home.appendingPathComponent(".local/bin/codex").path,
    ]
    guard let cli = paths.first(where: { fm.isExecutableFile(atPath: $0) }) else {
      throw InstallError(
        "Codex CLI was not found. Install Codex, then run this installer again or register the launcher manually."
      )
    }
    func matches() throws -> Bool {
      let result = try run(cli, ["mcp", "get", "atlas", "--json"], output: true)
      let json = try JSONSerialization.jsonObject(with: result) as? [String: Any]
      let transport = json?["transport"] as? [String: Any]
      return transport?["command"] as? String == launcher.path && json?["enabled"] as? Bool == true
    }
    if let existing = try? matches() {
      guard existing else {
        throw InstallError(
          "An existing atlas registration uses other settings. It was left unchanged.")
      }
      return "The existing Codex connection is ready."
    }
    guard
      text.range(
        of: #"(?m)^\s*\[\s*mcp_servers\s*\.\s*["']?atlas["']?\s*[.\]]"#, options: .regularExpression
      ) == nil
    else {
      throw InstallError(
        "There is already an atlas section in the Codex config. It was left unchanged.")
    }
    let enc = JSONEncoder()
    enc.outputFormatting = [.withoutEscapingSlashes]
    let path = String(decoding: try enc.encode(launcher.path), as: UTF8.self)
    let updated = Data(
      (text + "\n[mcp_servers.atlas]\ncommand = " + path
        + "\n\n[mcp_servers.atlas.tools.request_trash_review]\napproval_mode = \"prompt\"\n").utf8)
    if existed {
      let backup = configDir.appendingPathComponent("config.toml.before-atlas-" + UUID().uuidString)
      try original.write(to: backup, options: .withoutOverwriting)
      guard try Data(contentsOf: config) == original else {
        throw InstallError("Codex config changed during installation. Try connecting again.")
      }
    }
    try updated.write(to: config, options: existed ? .atomic : .withoutOverwriting)
    do {
      guard try matches() else { throw InstallError("Codex rejected the new registration.") }
    } catch {
      if try Data(contentsOf: config) == updated {
        if existed {
          try original.write(to: config, options: .atomic)
        } else {
          try fm.removeItem(at: config)
        }
      }
      throw error
    }
    return "Atlas is registered with Codex."
  }
}

#if INSTALL_TEST
  @main struct TestInstall {
    static func main() throws {
      umask(0o077)
      let home = URL(fileURLWithPath: CommandLine.arguments[1])
      let setup = Installer(
        home: home, resources: URL(fileURLWithPath: CommandLine.arguments[2]),
        configDir: home.appendingPathComponent(".codex"))
      try setup.install()
      print(try setup.connect())
    }
  }
#else
  @main struct InstallApp {
    @MainActor static func main() {
      umask(0o077)
      let application = NSApplication.shared
      application.setActivationPolicy(.regular)
      application.activate(ignoringOtherApps: true)
      let home = FileManager.default.homeDirectoryForCurrentUser
      let config =
        ProcessInfo.processInfo.environment["CODEX_HOME"].map { URL(fileURLWithPath: $0) }
        ?? home.appendingPathComponent(".codex")
      let setup = Installer(home: home, resources: Bundle.main.resourceURL!, configDir: config)
      let alert = NSAlert()
      alert.messageText = "Install Atlas for Codex"
      alert.informativeText =
        "Install Atlas Storage Analyzer, the local MCP server and Atlas Review for this user. The original Atlas app stays in place. No administrator access is needed.\n\nConnecting adds Atlas to \(setup.config.path) after backing up an existing config. Quit an older Atlas for Codex window before upgrading."
      alert.addButton(withTitle: "Install and Connect")
      alert.addButton(withTitle: "Install Only")
      alert.addButton(withTitle: "Cancel").keyEquivalent = "\u{1b}"
      let choice = alert.runModal()
      guard choice == .alertFirstButtonReturn || choice == .alertSecondButtonReturn else { return }
      let result = NSAlert()
      do {
        try setup.install()
      } catch {
        result.messageText = "Installation failed"
        result.informativeText = error.localizedDescription
        result.alertStyle = .critical
        result.runModal()
        return
      }
      result.messageText = "Atlas is installed"
      var message = "The MCP launcher is at \(setup.launcher.path)."
      if choice == .alertFirstButtonReturn {
        do { message = try setup.connect() + " Open a new Codex chat to use Atlas." } catch {
          result.messageText = "Atlas installed, Codex connection incomplete"
          message = error.localizedDescription + "\n\n" + message
        }
      }
      result.informativeText =
        message
        + "\n\nFind Atlas for Codex in your home Applications folder. You can now eject the disk image."
      result.addButton(withTitle: "Open Atlas")
      result.addButton(withTitle: "Done")
      if result.runModal() == .alertFirstButtonReturn { NSWorkspace.shared.open(setup.app) }
    }
  }
#endif
