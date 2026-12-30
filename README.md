# Atlas for Codex

Explore disk usage in the original **Atlas Storage Analyzer** interface, ask Codex about selected files, and review eligible items in a native macOS window before moving them to the Bin.

This repository contains the **Atlas MCP server**, **GUI modifications** and **SwiftUI review helper** for Apple Silicon Macs. It’s an independent project built on [MacStorageAtlas v1.2.0](https://github.com/Lachi90/MacStorageAtlas/releases/tag/v1.2.0).

## Download for Apple Silicon

**[Download Atlas for Codex 1.2.1 for macOS](https://github.com/Xarnder/AtlasMCP/releases/download/v1.2.1/Atlas-for-Codex-1.2.1-macOS-arm64.dmg)** · [Release notes and checksum](https://github.com/Xarnder/AtlasMCP/releases/tag/v1.2.1)

Requires macOS 14 or later and an Apple Silicon Mac. The DMG includes the GUI, MCP server, review helper and runtimes. Codex is installed separately. You do not need Xcode or the .NET SDK to use the DMG.

1. Install and open Codex on the new Mac first. Quit any previous Atlas for Codex window. Open the DMG and double-click **Install Atlas for Codex**.
2. Choose **Install and Connect** to install both components and register Atlas with Codex. Choose **Install Only** to leave your Codex config unchanged.
3. Open **Atlas for Codex** from your home folder’s **Applications** folder and eject the DMG. The installer leaves the stock Atlas app in place.
4. Quit and reopen Codex. In a new chat, ask **“Use Atlas to check server health.”** Once it responds, scan a folder in Atlas. Start a new selection on this Mac because selection IDs are local to each computer.

**Signing status:** This is an ad hoc signed community build without Apple notarization. Gatekeeper may block installation or launch. If blocked, see [Install from source](#install-from-source). No change to system security settings is required by the project.

The installer looks for the Codex CLI in the standard Codex and ChatGPT app bundles, Homebrew, /usr/local/bin and ~/.local/bin. If automatic registration fails and there is no existing atlas entry, use `codex mcp add atlas -- "$HOME/.local/bin/atlas-mcp"` with the CLI on PATH. For a custom CODEX_HOME, use **Install Only** and register from your configured shell.

### Optional setup check

For a guided check, leave the DMG in Downloads and save [setup-mac](https://raw.githubusercontent.com/Xarnder/AtlasMCP/main/scripts/setup-mac) there as well. Review the script, then run this in Terminal instead of opening the DMG manually.

```bash
/bin/bash ~/Downloads/setup-mac
```

The helper checks compatibility and the 1.2.1 checksum, opens the installer and ejects the disk when finished. Choose **Install and Connect**. After the installer closes, the helper checks the installed signatures and the enabled Codex server path. It never edits Codex settings itself. If you chose **Install Only**, a missing registration is expected.

To repeat just the installation checks, run `/bin/bash ~/Downloads/setup-mac --check`. Use the health request above to confirm Codex can actually start the server.

## How it works

1. Scan a folder in **Atlas for Codex**. Explore the treemap, browse the folder tree or open **Largest files**.
2. Check files and click **Copy prompt for analysis**. A confirmation appears after Atlas verifies the clipboard text.
3. Paste the prompt into Codex. The prompt contains a random selection ID. Codex uses the local MCP server to inspect selected and neighboring metadata, then sends a per-file assessment back to the **Codex** tab.
4. Read the risk, explanation and cleanup advice. For supported duplicates, choose **Compare local contents** if you consent to local file reads.
5. Choose **Review for Bin…** for eligible items. Check individual files in Atlas Review and inspect the final list before clicking the red confirmation button.

**A chat message or risk rating cannot authorize a move.** The review window starts with every file unchecked. Atlas never empties the Bin. Moving files there generally leaves disk space occupied until the Bin is emptied.

## Install from source

You’ll need an Apple Silicon Mac running macOS 14 or later, Xcode Command Line Tools with Swift, Git, Python 3 and the Codex CLI on your PATH. The first build needs internet access. The bootstrap script installs .NET SDK 10.0.405 under `~/.dotnet` if needed, fetches the pinned Atlas sources and runs upstream tests.

```sh
git clone https://github.com/Xarnder/AtlasMCP.git
cd AtlasMCP
scripts/bootstrap
scripts/install
scripts/configure-codex
scripts/verify
open "$HOME/Applications/Atlas for Codex.app"
```

Open a fresh Codex chat after registration. To check the connection, ask “Use Atlas to check server health and list my mounted volumes.” If the tools are missing, restart Codex and check `codex mcp get atlas`.

To build without installing, run `scripts/build` after bootstrap. To generate a DMG and checksum in `release/`, run `scripts/dmg`. Use `scripts/test-dmg` on a development Mac with Codex installed to test the mounted payload in a temporary home directory. The app bundles are locally signed. The installer leaves the stock Atlas application in place.

| Component | Location |
| --- | --- |
| Original-interface GUI | `~/Applications/Atlas for Codex.app` |
| MCP launcher | `~/.local/bin/atlas-mcp` |
| Versioned builds | `~/.local/opt/atlas-mcp/` |
| Settings, scan history and receipts | `~/Library/Application Support/AtlasMCP/` |
| Codex registration | `$CODEX_HOME/config.toml`, defaulting to `~/.codex/config.toml` |

Registration backs up the active config and requests per-call prompting for local review. The host’s approval settings still apply.

## What can Atlas inspect or move?

**Analysis.** Select up to 20 individual files from at most 12 non-overlapping parent folders. Checked files take priority over basket items and the currently selected file. Keep the window open and the selection unchanged while waiting for the report. Selection IDs expire after 24 hours and require the saved scan.

**Privacy.** Atlas indexes immediate parent folders, including hidden entries subject to exclusions. The copied prompt omits filenames. Using the prompt makes selected paths, sizes, dates and nearby metadata available to Codex. Choose folders carefully. The local server uses STDIO and private SQLite storage. Duplicate comparison reads contents locally only with explicit opt-in.

**Cleanup.** The GUI offers review for low-risk candidates that pass separate local checks. Supported cases include verified duplicates directly in Downloads with a retained copy, and certain Chrome and pip cache entries with matching metadata. Quit Chrome or stop pip first. Application state, unsupported caches and external drives remain advice-only. Old age or large size alone cannot establish that a file is disposable.

**Recovery.** Inspect Finder’s Bin and use Put Back where available. Recovery is never guaranteed. Check the original location and the Bin for any uncertain receipt before taking further action.

See [privacy and safeguards](SECURITY.md) for filesystem limitations, TCC permissions and retention, and the [28-tool reference](TOOLS.md) for MCP calls.

## Try these prompts

- “Scan Downloads and list the 20 largest files by allocated size. Stop at the report.”
- “Explain which folders are using the most developer storage and flag anything that could contain application state.”
- “Compare my last two scans of this folder and highlight growth and coverage differences.”
- “I consent to local duplicate comparison in Downloads. Rank verified copies and explain which file would be retained.”

## Development

| Source | Purpose |
| --- | --- |
| [server](server/) | C# MCP tools, scan jobs, SQLite history, selection reports and review sessions |
| [atlas-ui](atlas-ui/) | Avalonia controls, view model changes, clipboard feedback and tests |
| [scripts/stage-ui.py](scripts/stage-ui.py) | Applies the GUI changes to a generated copy of pinned upstream sources |
| [Review.swift](Review.swift) and [guard.c](guard.c) | SwiftUI review, native file checks and Foundation Bin operation |
| [tests](tests/) | Synthetic MCP, storage, selection and cleanup checks |

After installation, run `scripts/test` for automated tests and `python3 tests/codex.py --selection` for a Codex app-server round trip. The latter requires a configured Codex CLI. Automated cleanup tests use a fake Bin. The separate `--live` option opens real review for disposable fixtures and requires a person at the Mac.

- `scripts/update` fetches upstream changes for inspection. Review the diff and adjust the pin and checkout before rebuilding.
- `scripts/rollback` switches to the previous installed build when available.
- `scripts/uninstall` removes the registration and launchers, archives installed builds locally, and preserves settings and history.

## Attribution

The build fetches [MacStorageAtlas at commit 19dc3ed](https://github.com/Lachi90/MacStorageAtlas/tree/19dc3ed894a163f4af73fc98ddeb045dff867d42) by Christian Lachmann. Its [MIT license and copyright notice](third_party/MacStorageAtlas/LICENSE) are included. The upstream source tree and generated binaries are excluded from this repository. See the [changelog](CHANGELOG.md) for local modifications.
