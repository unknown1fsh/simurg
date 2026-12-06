<div align="center">

🌐 **English** · [Türkçe](README.tr.md)

<img src="assets/brand/logo-512.png" alt="Simurg logo" width="148" />

# Simurg

### Legendary care for your PC

*Like the bird reborn from its ashes: it cleans, repairs and revives your Windows, but first it swears to do no harm.*

[![Download](https://img.shields.io/github/v/release/unknown1fsh/simurg?label=Download&style=for-the-badge&color=FF7A00&labelColor=0A0A0C)](https://github.com/unknown1fsh/simurg/releases/latest)
![Windows 11](https://img.shields.io/badge/Windows-11%20%7C%2010%2022H2-FFB000?style=for-the-badge&labelColor=0A0A0C&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-FF3D00?style=for-the-badge&labelColor=0A0A0C&logo=dotnet&logoColor=white)
![No telemetry](https://img.shields.io/badge/telemetry-none-22C55E?style=for-the-badge&labelColor=0A0A0C)
[![MIT](https://img.shields.io/badge/license-MIT-FFFFFF?style=for-the-badge&labelColor=0A0A0C)](LICENSE)

**[⬇️ Download Simurg](https://github.com/unknown1fsh/simurg/releases/latest)** · [Features](#-what-it-does) · [Safety net](#%EF%B8%8F-safety-net-first-do-no-harm) · [Command line](#%EF%B8%8F-command-line-scc)

<table>
<tr>
<td align="center"><img src="docs/images/dashboard-en.png" alt="Simurg dashboard in English" width="420" /><br /><sub>🇬🇧 English</sub></td>
<td align="center"><img src="docs/images/dashboard-tr.png" alt="Simurg dashboard in Turkish" width="420" /><br /><sub>🇹🇷 Türkçe</sub></td>
</tr>
</table>

</div>

---

## 🔥 The legend

In Eastern legend the **Simurg** is the immortal bird that carries all the world's knowledge and heals the wounded
with a single feather. This program does the same job: it knows what your PC needs, fixes it, and **never makes
anything up**.

Most maintenance tools shout "1,247 problems found!", patch your registry, "free up" your RAM and claim "your PC is
34% faster". Simurg does none of that.

| Others | Simurg |
|---|---|
| Scary problem counts | Every finding says what it is, **why it matters**, the gain and a risk badge |
| "34% faster!" | Only **measured** values: space freed, startup items, boot time, before/after |
| Deletion with no way back | Preview → Apply → Verify → **One-click undo** |
| RAM booster, registry defrag, defragging SSDs | **No placebo.** It says plainly why they are left out |
| Ads, bundleware, telemetry | **None.** It goes online only for actions you start |
| Everything runs as administrator | The UI **never** runs elevated; privileged work lives in a locked-down service |
| Settings buried in menus | A **first-run wizard**: language, preferences, ready in seconds |
| One language | **English and Turkish**, chosen on first launch |

## ✨ What it does

<table>
<tr>
<td width="50%" valign="top">

### 🩺 Health score
One-click **PC Check**. Every point of the 0–100 score shows the finding it comes from ("−5: Pending updates").
Information that cannot be read never lowers the score. 30/90-day trends and before/after metrics.

### 🧹 Cleaning
Windows and user Temp, thumbnail and shader caches, error reports, memory dumps.
Chrome, Edge, Firefox, Brave, Opera, Vivaldi: **multiple profiles**, cache, history and cookies chosen separately.
Discord, Teams, Slack, Spotify, Steam and VS Code caches. Developer caches and stale build output.
**winapp2.ini** importer (community rules, preview required).

### ⚡ Optimization
Startup manager (compatible with Task Manager; it disables, it does not delete), service profiles (critical services
locked), Windows settings (web search, suggestions, Copilot, Recall, classic context menu), context-menu cleanup,
HDD defrag / SSD TRIM (Windows' own engine), Game Mode.

</td>
<td width="50%" valign="top">

### 🔒 Privacy and security
Trace cleaner (Run history, recent items, Office MRU), privacy settings through **documented** policy keys only, with a
**drift warning** if Windows reverts them. A timeline of which app used your camera, microphone or location, and
when. Defender, Firewall, UAC, SmartScreen, BitLocker, Secure Boot, TPM, open ports: a read-only status report.

### 🔄 Updates
App updates through **winget**. Drivers only from **Windows Update**; no third-party driver sites.

### 🧰 Toolbox
Repair center (SFC, DISM, chkdsk, Windows Update reset), uninstaller with leftover scan, disk map, duplicate finder
(XxHash3), file lock finder, Store apps, Windows Sandbox launcher, optional VirusTotal **hash** lookup (no file is
uploaded).

### 📈 Monitoring
Live CPU, memory, disk and network rings, charts of the last 2 minutes, top processes, hardware inventory.

</td>
</tr>
</table>

<div align="center">
<img src="docs/images/monitoring.png" alt="Monitoring: live CPU, memory, disk and network" width="49%" />
<img src="docs/images/cleaning.png" alt="Cleaning: action cards with risk badges" width="49%" />
</div>

## 🛡️ Safety net: first, do no harm

At Simurg's heart is a **safety layer** that every feature goes through ([SAFETY.md](docs/SAFETY.md)).

- **Change journal:** every change is written to SQLite **before** it is applied. Even after a power cut, unfinished
  work is found at the next start and can be undone.
- **Quarantine:** risky files are not deleted; they wait in quarantine for 7 days. Registry changes are backed up as
  `.reg` files first.
- **System restore point:** created before moderate- and higher-risk operations. If it cannot be created, Simurg does
  not carry on silently.
- **Forbidden zone:** System32, your documents and OneDrive folders can never be targets. Junctions and symlinks are
  not followed. Defender, Firewall, UAC, SmartScreen and BitLocker are never weakened; Simurg only suggests hardening.
- **Least privilege:** the UI runs as a standard user. The privileged engine is a Windows service that accepts only
  predefined, validated commands; it never accepts a free-form command or path.
- **Undo timeline:** any past operation can be undone with one click; steps that cannot be undone are clearly marked.

## 📥 Installation

1. Download **`Simurg-Setup-<version>-x64.exe`** from the [Releases](https://github.com/unknown1fsh/simurg/releases/latest)
   page.
2. Run it and follow the setup wizard; it asks whether you want a desktop icon.
3. Open **Simurg** from the Start menu or the desktop. A short first-run wizard asks for your language (**English** or
   **Türkçe**) and preferences (floating button, start with Windows, alerts, expert mode), then gets the app ready:
   it connects to the engine, checks System Protection and runs the first PC check. Everything can be changed later
   in *Settings*.

> [!NOTE]
> Early releases are not code-signed yet. Windows SmartScreen may say "Windows protected your PC":
> **More info → Run anyway**. You can check your download against the **SHA-256** hash on the release page:
> `Get-FileHash .\Simurg-Setup-<version>-x64.exe`

- **Update:** just run the new version's Setup.exe. Open Simurg windows are closed, the old version is fully removed
  by its own uninstaller, and the new one is installed. Your settings, history and quarantine are kept.
- **Uninstall:** *Settings → Apps*, or `C:\Program Files\Simurg\Uninstall.exe`. Your data is kept by default; to
  remove it too: `Simurg-Setup-<version>-x64.exe /uninstall REMOVEDATA=1`
- **Enterprise / silent install:** `msiexec /i Simurg-<version>-x64.msi /qn DESKTOPSHORTCUT=0`

**Requirements:** Windows 11 (23H2, 24H2, 25H2) x64. Windows 10 22H2 is supported on a best-effort basis. No need to
install .NET; the runtime is bundled.

## ⌨️ Command line: `scc`

Everything is scriptable ([CLI.md](docs/CLI.md)):

```powershell
scc status                          # engine and System Protection status
scc health                          # explainable health score (read-only)
scc clean --profile safe --dry-run  # show what would change, change nothing
scc quick-clean                     # Safe items only
scc history                         # recent changes
scc rollback <id>                   # undo
scc report security.status --format html --output report.html
```

Exit codes: `0` success · `1` usage · `2` engine unavailable · `3` failed/cancelled · `4` completed with errors.

## 🏗️ Architecture

```
┌────────────────────────────┐   Named pipe (ACL-protected, closed command list)   ┌───────────────────────────────┐
│ Simurg.exe   (WPF, user)   │ ◄─────────────────────────────────────────────────► │ Simurg.Engine (Windows service)│
│ Simurg.Tray  (tray, GDI)   │                                                     │ journal · quarantine · undo   │
│ scc.exe      (command line)│                                                     │ restore point · scheduler     │
└────────────────────────────┘                                                     └───────────────────────────────┘
```

**.NET 10 · WPF + WPF-UI · CommunityToolkit.Mvvm · CsWin32 · SQLite · Serilog · WiX v6.**
Layer boundaries are enforced by tests: the UI can never reference privileged code. Details:
[ARCHITECTURE.md](docs/ARCHITECTURE.md) · [ADRs](docs/ADR) · [IPC protocol](docs/IPC-PROTOCOL.md) ·
[Scoring](docs/SCORING.md) (design docs are in Turkish).

### Building from source

```powershell
dotnet build SsayCare.slnx
dotnet test --solution SsayCare.slnx
.\scripts\build-installer.ps1            # MSI + Setup.exe → artifacts\installer\x64
```

> [!WARNING]
> Destructive integration tests run only inside **Windows Sandbox** ([SANDBOX-VERIFY.md](docs/SANDBOX-VERIFY.md)).
> Do not run them on your development machine.

## 📜 License

[MIT](LICENSE). Simurg is free and will stay that way.

---

<div align="center">

<img src="assets/brand/logo-512.png" alt="" width="40" />

**Simurg**: care reborn from the ashes.

</div>
