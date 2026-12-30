# Desktop remote-client / session-manager landscape (MobaXterm class), as of 2026-12-07

Scope: SSH terminals with session managers, file transfer, tunnelling and multi-protocol remote access. Windows is the primary platform. Verification date for everything marked "(2026-12)" is 2026-12-07. Primary sources used: vendor changelogs and pricing pages, GitHub REST API metadata (stars, licence, pushed_at, latest release), raw package.json and source files. Where only a search-engine summary was available I say so. Statements without a URL are not in this file; anything from my own background knowledge is labelled "unverified background".

Group A = popular / commercial / freemium. Group B = open source.

---

## 1. Per product: licence, pricing, platforms, stack, SSH library, latest release, maintenance

### Takeaway
Group A is split between Windows-only incumbents (MobaXterm, Bitvise, SecureCRT, Xshell) and cross-platform, cloud-synced newcomers (Termius, Royal TS/TSX, RDM). Every Group A product I could check shipped a release in Oct-Nov 2026. In Group B the active leaders by stars are Tabby (~75.7k), Electerm (~15.8k), Termix (~15.8k) and XPipe (~14.7k), but WindTerm (~32.8k stars) has had no push since 2025-03-11 and Snowflake/Muon none since 2024-05-04. Almost all open-source newcomers are Electron/TypeScript, Java/JavaFX or Rust/Tauri; the ones with a verifiable SSH library use russh (Tabby) or ssh2 (Electerm).

### Cited Findings

#### Group A

**MobaXterm (Mobatek)**
- Proprietary freemium. Home = free; Professional = "$69 or EUR 49 per user, excluding tax", volume discounts. Home limits: 12 sessions, 2 SSH tunnels, 4 macros, network daemons (Tftp, Nfs, Cron) capped at 360 s. Pro removes all of them — [Mobatek download page](https://mobaxterm.mobatek.net/download.html)
- Latest stable on the Home Edition page: v26.6, changelog dated 2026-10-25 (previous 26.5 on 2026-09-11). 26.6 added a 64-bit RDP engine and an IME composition tool. Tabs per instance raised 36 -> 100 in 22.3; custom session icons 32 -> 64 in 25.2. The Customizer (branded builds) is Pro-only — [Home Edition page](https://mobaxterm.mobatek.net/download-home-edition.html)
- Preview 26.7_Preview2 dated 2026-12-01 (embedded X server updated to 21.1.26, deprecation notice for the 32-bit CygUtils.plugin; 32-bit builds no longer get the latest security fixes). 26.5_Preview1 (2026-06-29) added WebAuthn redirection for RDP sessions — [Mobatek preview page](https://mobaxterm.mobatek.net/preview.html) (read via search summary, not a direct fetch)
- Version-number conflict: a third-party tracker named 26.6 and an Italian mirror 26.5; one search summary quoted "26.4 (2026-06-11)". I treat the official Home Edition page (26.6) as authoritative — [versio.io](https://www.versio.io/en/product-release-end-of-life-eol-mobatek-mobaxterm.html)
- Feature list (official): tabbed terminal with bundled Unix tools; sessions SSH, Telnet, Rlogin, RDP, VNC, XDMCP, FTP, SFTP, Serial; automatic SFTP browser in the left sidebar with drag and drop; X.org-based X11 server (OpenGL, Composite, Randr) with automatic X11 forwarding; multi-execution; embedded network servers; SSH gateway (jump host) for SSH/Telnet/RDP/VNC; graphical SSH tunnel manager; MobApt package manager (apt-get style); MobaTextEditor (double-click remote file edit); macros; password manager with master password; syntax highlighting of terminal output — [Mobatek features](https://mobaxterm.mobatek.net/features.html)
- Platform: the pages describe Windows builds including portable and 32-bit; I found no macOS/Linux build in any source (see Gaps).
- Security advisories 2026 (all local code execution via search-path/DLL loading or missing integrity check): CVE-2026-25866 (WinExec of Notepad++ without full path, before 26.1, CVSS 4.0 8.5 from VulnCheck) — [NVD](https://nvd.nist.gov/vuln/detail/CVE-2026-25866); CVE-2026-6421 (msimg32.dll search path, up to 26.1, fixed 26.2) — [NVD](https://nvd.nist.gov/vuln/detail/CVE-2026-6421); CVE-2026-11879 and CVE-2026-11967 (DLL loaded from user-writable temp dir / next to portable exe, 26.3, fixed 26.4) — [INCIBE](https://www.incibe.es/en/incibe-cert/early-warning/vulnerabilities/CVE-2026-11879); a CygUtils64.plugin integrity-check advisory (26.4 portable, fix 26.5; the CVE id and dates in the search summary looked inconsistent, so verify) — [INCIBE](https://www.incibe.es/en/incibe-cert/notices/aviso/lack-integrity-checks-mobateks-mobaxterm)

**Bitvise SSH Client**
- Free for all uses including organisations; closed source. Windows only: 32/64-bit, Vista SP1/Server 2008 through Windows 11/Server 2025 — [Bitvise SSH Client](https://bitvise.com/ssh-client)
- Latest: 9.69 (2026-11-16): SFTP compatibility fix for servers (AIX, Diplomat MFT) broken by stricter checks in 9.67; a SFTP protocol error now closes only that channel. 9.67 (2026-11-09): fixed SSH protocol and key-handling security issues "some of which could affect connections before the host key is trusted", dropped XP/2003, added hybrid post-quantum signature MLDSA44_Ed25519 (not in FIPS mode), separate host-key and client-key algorithm settings, compression off by default, multiple Remote Desktop destinations per profile. 9.66 (2026-07-20) fixed CVE-2026-7162 (WinFsp local privilege escalation in the SFTP-drive feature). 9.65 (2026-07-11) added key-exchange and keep-alive timeouts and dark mode for the terminal title/scrollbar — [Bitvise version history](https://bitvise.com/ssh-client-version-history)
- Features: graphical SFTP with resume, directory mirroring and SFTP drive mapping (via WinFsp); scriptable `sftpc`; terminal (bvterm, xterm, VT-100) and `stermc`; port forwarding including server-side forwarding and scriptable `stnlc`; integrated dynamic tunnelling via SOCKS4/4A/5 and HTTP CONNECT proxies; GSSAPI/Kerberos SSO; FTP-to-SFTP bridge; Ed25519/ECDSA/RSA keys; automatic reconnect after interruption; terminal session recording — [Bitvise SSH Client](https://bitvise.com/ssh-client), [Bitvise Tunnelier page](https://bitvise.com/tunnelier)
- Official page does not mention FIDO2, built-in agent or SSH certificates (page extract only; not proven absent).

**PuTTY (and forks)**
- Latest 0.85 (2026-08-16): fixes remotely triggerable use-after-free in Pageant, buffer overflow with OpenSSH encrypt-then-MAC modes, buffer overflow in private-key decryption, plus two DoS issues. 0.84 (2026-05-22): double-free in RSA key exchange, crash in NIST ECDSA verification, Telnet/Rlogin trust-sigil spoof after proxy auth, new "run a command before connecting" (Wake-on-LAN, port knock), SSH CA config fix on Unix. 0.83 (2025-02-08): ML-KEM post-quantum key exchange (NTRU Prime since 0.78) — [PuTTY changes](https://www.chiark.greenend.org.uk/~sgtatham/putty/changes.html), [0.83 announcement](https://lists.tartarus.org/pipermail/putty-announce/2025/000041.html)
- Licence (MIT), C implementation, own SSH stack: unverified background; not fetched.
- KiTTY and SuperPuTTY: I could not retrieve usable data (KiTTY page returned only its title; SuperPuTTY releases API 404). See Gaps. A PuTTY Plus fork (0.83 R3) exists with clickable URLs — [newreleases.io](https://newreleases.io/project/github/SilverGreen93/putty/release/PlusR3) (unofficial fork, search snippet only).

**SecureCRT / SecureFX (VanDyke)**
- Latest SecureCRT 9.7.4 "Official", 2026-11-03, bug fixes only (malformed-packet crash in SSH2 key exchange, TUI colours, keyboard-interactive prompts with embedded LF); lists Windows, macOS and Linux fixes, i.e. all three platforms — [VanDyke history](https://www.vandyke.com/products/securecrt/history.txt)
- Pricing, licence terms, feature list: not retrieved (Gaps).

**Xshell / Xftp (NetSarang, now Xshell family under Netsarang)**
- Perpetual licences with 1 year of maintenance: Xshell $119 (single user, up to 2 devices), Xshell Plus (Xshell + Xftp) $139, Xmanager Power Suite $399. A free licence for home/school exists (terms not shown) — [NetSarang pricing](https://www.netsarang.com/en/xshell-pricing/)
- Updates: 2026-11-11 per-session OpenSSH certificates, serial port chosen at session start, quick-command colours, automatic SFTP/SCP switch for Dropbear servers (routers); 2026-10-15 Local Shell fonts and Local Shell (PowerShell, WSL) through Windows ConPTY, Xagent key ordering — [NetSarang what's new](https://www.netsarang.com/en/whats-new/?product=xshell). Version numbers not shown on that page.
- Windows-centric; stack unknown (Gaps).

**Termius**
- Plans: Starter free (local vault, SSH and SFTP, AI-assisted autocomplete, port forwarding); Pro $10/month billed annually (cloud vault, sync mobile+desktop, session logs, snippet automation); Team $20/seat/month annually (shared vault, real-time collaboration, shared session logs); Business $30/seat/month (multiple vaults, granular access, SAML SSO add-on); Enterprise custom (SSO, SOC 2 Type II report) — [Termius pricing](https://termius.com/pricing)
- Desktop is Electron: changelog 10.0.6 (2026-09-17) "updates to Electron 43"; later releases 10.1.0 (2026-09-21) made Proxy, Agent Forwarding, Host chains and Serial free; 10.2.x fixed Mosh failing after Tailscale SSH auth; 10.3.0 (2026-10-28) and 10.4.1 (2026-11-09, fixes CVE-2024-57061) security fixes; MultiKey auth stops working after 2026-10-15 in favour of "SSH ID" — [Termius changelog](https://docs.termius.com/changelog) (the CVE id "CVE-2026-115570" quoted there for 10.3.0 looks malformed; verify)
- Platforms: desktop plus mobile (Termius for iOS appears in the App Store listing); Windows/macOS/Linux desktop — [Termius docs index via search](https://docs.termius.com/llms-full.txt) (not directly fetched).

**Royal TS / Royal TSX (Royal Apps)**
- Connection types: RDP, SSH, Telnet, VNC, Web, FTP/SFTP/SCP file transfer, TeamViewer, VMware, Hyper-V, PowerShell, plus Performance View, Windows Events/Services/Processes; secure-gateway tunnelling for RDP/VNC/SSH/Telnet; credentials reusable and inherited from folders, encrypted, dynamic credentials, LastPass and KeePass integration — [Royal TS features](https://www.royalapps.com/ts/win/features)
- Pricing: Lite free (10 connections, 10 credentials, 1 document); Single User EUR 49 one-time (older page) — same source. Newer licensing blog: perpetual licences, new purchases include five years of maintenance; v26.x line replaces Royal TS V7 / Royal TSX V6 / Royal Server V5; USD prices Desktop Individual $79, Site $1,799, Global $3,799; Royal TS 7.0 added native ARM64 and a Windows 11 look — [Royal Apps licensing](https://blog.royalapps.com/blog/licensing-and-versioning), [Royal TS 7.0](https://royalapplications.com/ts/win/features-new) (search snippets; date of the licensing post not confirmed; no confirmed v26.x release date).
- Royal TSX is the macOS edition (Windows: Royal TS). Electron claim in a competitor's post is not reliable (see Q7); stack otherwise unknown.

**Remote Desktop Manager (Devolutions)**
- Free edition: single user, not time-limited; commercial use allowed but individual use only. Paid editions are per named user, billed annually (a Workforce password-management tier is $48/user/year); Enterprise custom. Third-party sites quote $25-30 per user per month, which conflicts with the vendor's per-year framing — [Devolutions pricing via search](https://devolutions.net/pricing/), [Capterra](https://www.capterra.com/p/152245/Remote-Desktop-Manager/pricing/). The vendor pricing page itself returned 404 on one URL and I could not confirm current Team-tier prices.

**WinSCP**
- Latest released: 6.7.1 (2026-11-11): fixes remote-code-execution path via handled URLs loading PuTTY/GSS library settings, memory leak in encrypted HTTP/S3/WebDAV connections. 6.7 (2026-10-14) adds crash reporting. 6.8 and 6.7.2 listed 2026-12-03 as "not released yet" — [WinSCP history](https://winscp.net/eng/docs/history)
- The changelog confirms HTTP, S3 and WebDAV protocol support in the product; SFTP/SCP/FTP(S), GPL licence and C++Builder/.NET stack are unverified background.

**Alternative access models**
- Tailscale SSH: Tailscale's own SSH server takes over port 22 on the tailnet IP; authentication uses node identity/WireGuard keys (no SSH keys), policy via `ssh` rules in the tailnet policy file, "check" mode forces IdP re-auth/MFA (default 12 h), host keys distributed via control plane, session recording supported; server component only on Linux and macOS (open-source tailscaled), Windows only as a client; port 22 only; available on all plans — [Tailscale SSH docs](https://tailscale.com/kb/1193/tailscale-ssh)
- Teleport: certificate-based short-lived credentials, session recording and RBAC via `tsh` and Teleport Connect (outline only retrieved); latest GitHub release v18.11.10 (2026-11-16) — [Teleport docs](https://goteleport.com/docs/connect-your-client/tsh/), [GitHub API](https://api.github.com/repos/gravitational/teleport/releases/latest)

#### Group B

| Project | Licence | Stars | Lang (GitHub) | Last push | Latest release | Source |
|---|---|---|---|---|---|---|
| Tabby | MIT | 75,746 | TypeScript | 2026-12-07 | v1.0.238, 2026-10-07 | [repo](https://api.github.com/repos/Eugeny/tabby), [release](https://api.github.com/repos/Eugeny/tabby/releases/latest) |
| WindTerm | none in GitHub metadata; README: free for commercial use, released code (excl. thirdparty) Apache-2.0, "partially open source" | 32,837 | C | 2025-03-11 | 2.7.0, 2025-03-11 | [repo](https://api.github.com/repos/kingToolbox/WindTerm), [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md) |
| Electerm | MIT | 15,801 | JavaScript | 2026-12-07 | package.json 6.3.6 | [repo](https://api.github.com/repos/electerm/electerm), [package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json) |
| Termix | Apache-2.0 | ~15.8k (third-party listing, Nov 2026) | unknown | unknown | unknown | [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md), [listing](https://www.opensourcealternatives.to/item/termix) |
| XPipe | Apache-2.0 open core (closed-source extensions shipped for paid features) | 14,680 | Java | 2026-12-02 | 24.14, 2026-12-02 (last v24; v25 in xpipe-ptb) | [repo](https://api.github.com/repos/xpipe-io/xpipe), [release](https://api.github.com/repos/xpipe-io/xpipe/releases/latest), [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md) |
| mRemoteNG | GPL-2.0 | 11,260 | C# | 2026-12-06 | stable unclear; prerelease nightlies 1.78.2-NB up to 2026-11-11 | [repo](https://api.github.com/repos/mRemoteNG/mRemoteNG), [releases](https://api.github.com/repos/mRemoteNG/mRemoteNG/releases?per_page=5) |
| 1Remote | GPL-3.0 | 6,184 | C# | 2026-12-04 | 1.3.1, 2026-10-16 | [repo](https://api.github.com/repos/1Remote/1Remote), [release](https://api.github.com/repos/1Remote/1Remote/releases/latest) |
| Snowflake (ex-Muon) | GPL-3.0 | 2,251 | Java | 2024-05-04 | unknown | [repo](https://api.github.com/repos/subhra74/snowflake) |
| Apache Guacamole | Apache-2.0 (background) | unknown | C server / Java client | unknown | 1.6.0, 2025-06-22 | [releases](https://guacamole.apache.org/releases/) |
| Remmina | GPL (background) | n/a | C | unknown | 1.4.44 (date not shown) | [changelog](https://gitlab.com/Remmina/Remmina/-/raw/master/CHANGELOG.md) |

- Tabby: SSH implemented with the `russh` package (`import * as russh from 'russh'` in `tabby-ssh/src/session/ssh.ts`); the `tabby-ssh` package.json lists only a SOCKS lib, not an SSH library — [ssh.ts](https://raw.githubusercontent.com/Eugeny/tabby/master/tabby-ssh/src/session/ssh.ts), [package.json](https://raw.githubusercontent.com/Eugeny/tabby/master/tabby-ssh/package.json). Whether `russh` is the Rust crate via bindings or an in-repo TS module: unknown. Electron: unverified background.
- Electerm 6.3.6 dependencies: `@electerm/ssh2` 1.24.1 (a fork of ssh2), `ssh-config-loader`, `ssh2-scp`, `basic-ftp`, `serialport` 13, `ironrdp-wasm` 1.3.0 (RDP), `@novnc/novnc` 1.7.0 (VNC), `@xterm/xterm`, `node-pty`, Electron 44.11.5 — [package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json). GitHub description: terminal, SSH, SFTP, FTP, Telnet, serial, RDP, VNC, Spice on Linux, macOS, Windows, Android, HarmonyOS, iOS — [repo](https://api.github.com/repos/electerm/electerm).
- WindTerm: README claims it is free for commercial use; only partially open source, so the GitHub repo cannot rebuild the product; implementation language/toolkit not stated in README — [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md). GitHub language C.
- XPipe: Windows .msi x64/ARM64, portable zip, Chocolatey/winget/Scoop; works with cmd, PowerShell, WSL, Cygwin, MSYS2; it launches your own terminal rather than being a terminal emulator; pricing Community free (unlimited connections, file management, scripting, vault git sync), Homelab $5/month or $40/year, Professional $10/month or $80/year, Enterprise custom; no account required — [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md), [pricing](https://xpipe.io/pricing). Blog: XPipe 21 (2026-02-09), 22 (2026-03-26), 23 (2026-05-23), 24 (2026-09-04) — [XPipe blog](https://xpipe.io/blog) (search summary).
- mRemoteNG: its `releases/latest` endpoint returns v1.76.20 from 2019, i.e. the "latest" flag is not used; the repo is clearly active via nightly pre-releases. Latest stable version number: unknown (Gaps) — [API](https://api.github.com/repos/mRemoteNG/mRemoteNG/releases/latest).
- 1Remote 1.3.1: builds for .NET 9/10/11, fix for SSH private-key setting lost across save/restart, tab-detach fixes — [release](https://api.github.com/repos/1Remote/1Remote/releases/latest). README returned 404.
- Snowflake: last push 2024-05-04, not archived; inferred dormant.
- Termix: web + desktop (Windows x64/arm64, macOS, Linux) + iOS/Android; plugin architecture; SQLite/PostgreSQL/MySQL; stack and SSH library not stated in README — [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md). A February 2026 review argues the "Termius alternative" framing is wrong because Termix is self-hosted-server-centric — [Substack](https://opensourceisfun.substack.com/p/termix-a-free-open-source-self-hosted).
- Remmina 1.4.44 changelog: AAD auth for RDP, Azure Virtual Desktop, WebAuthn/FIDO2 passthrough, Wayland multi-monitor, SPICE multi-monitor, SSH layout splitting, clipboard file transfer — [changelog](https://gitlab.com/Remmina/Remmina/-/raw/master/CHANGELOG.md). Linux-only desktop (background).
- Newcomers 2025-26 (small, early-stage, mostly via AlternativeTo listing): Oryxis (desktop, encrypted local vault, no cloud account), AnySCP (Tauri, SSH + SFTP + S3 browser), Voltius (local-first SSH/SFTP/Serial with E2EE sync, freemium not open source), Termimus (self-hosted, zero-knowledge sync), OmnySSH, Termiaxial (Rust/Tauri, marketed at about 1/10 the RAM of Electron apps; author's own claim) — [AlternativeTo](https://alternativeto.net/software/serverauditor/), [dev.to](https://dev.to/angga_prabuwisesa_0d016cd/built-a-ssh-client-that-uses-110th-ram-of-electron-apps-rust-tauri-v2-5b17). Star counts and maintenance not verified.

### Inferences
- Maintenance status (2026-12): active = MobaXterm, Bitvise, PuTTY, SecureCRT, Xshell, Termius, WinSCP, Tabby, Electerm, XPipe, mRemoteNG, 1Remote, Termix, Teleport. Dormant = WindTerm (21 months since last push) and Snowflake/Muon (31 months). Unknown = KiTTY, SuperPuTTY, Guacamole (1.6.0 is 17 months old), Remmina date.
- The only open-source project in the list that matches MobaXterm's Windows-native bundle (X server + SFTP sidebar + multiexec) is none; the closest are WindTerm (dormant) and Tabby (plugin SFTP tab, no bundled X server).
- Tabby (russh) and Electerm (ssh2 fork) show the two common "buy, don't write" choices for an SSH stack: a Rust or Node library. The commercial Windows incumbents appear to ship their own SSH implementations, but I did not verify this for any of them.

### Gaps
- MobaXterm, Bitvise, SecureCRT, Xshell implementation stacks and SSH libraries: not found in a primary source this session (unverified background only: MoTTY, a PuTTY derivative, plus Cygwin for MobaXterm; Bitvise own implementation).
- KiTTY and SuperPuTTY: version, date, licence unknown.
- SecureCRT/SecureFX price and licence terms; Xshell version numbers; RDM current Team price; Royal TS v26.x release date; Termius desktop stack other than Electron.
- mRemoteNG latest stable tag; Guacamole and Remmina release dates and star counts; Snowflake release version.
- MobaXterm platform support beyond Windows: not confirmed in a source.

---

## 2. Protocol support matrix

### Takeaway
SSH/SFTP is universal; Telnet and serial are nearly universal; RDP/VNC separates the "connection managers" (MobaXterm, Royal TS, RDM, mRemoteNG, 1Remote, Remmina, Termix, Electerm, XPipe) from the pure SSH tools (PuTTY, Bitvise, Xshell, SecureCRT, Termius, Tabby, WindTerm). A bundled X server is rare: MobaXterm has it and Xshell sells it as the separate Xmanager product. Mosh is rare (Termius has it; WindTerm lists it as planned).

### Cited Findings
- MobaXterm: SSH, Telnet, Rlogin, RSH (X11 sessions), RDP, VNC, XDMCP, FTP, SFTP, Serial; bundled X.org-based X server; SSH gateway for SSH/Telnet/RDP/VNC — [features](https://mobaxterm.mobatek.net/features.html). WSL: no evidence found in its feature page.
- Bitvise: SSH terminal, SFTP, tunnelling, SOCKS/HTTP-CONNECT proxy chaining, FTP-to-SFTP bridge; from 9.67 multiple Remote Desktop destinations per profile (RDP through the tunnel; the client hosts no RDP engine as far as the extract says) — [client page](https://bitvise.com/ssh-client), [history](https://bitvise.com/ssh-client-version-history)
- PuTTY: SSH, Telnet, Rlogin, serial, raw — background knowledge only; official 0.84 notes mention Telnet and Rlogin handling — [changes](https://www.chiark.greenend.org.uk/~sgtatham/putty/changes.html)
- Xshell/Xftp: SSH, SFTP, SCP, serial, Local Shell via ConPTY (PowerShell, WSL); Xmanager (X server) is sold in the Power Suite bundle — [what's new](https://www.netsarang.com/en/whats-new/?product=xshell), [pricing](https://www.netsarang.com/en/xshell-pricing/)
- Termius: SSH, SFTP, Telnet?, Mosh (a 10.2.x fix concerns Mosh), Serial (free since 10.1.0), proxy, host chains, agent forwarding, port forwarding — [changelog](https://docs.termius.com/changelog), [pricing](https://termius.com/pricing). Telnet not confirmed.
- Royal TS: RDP, SSH, Telnet, VNC, Web, FTP/SFTP/SCP, TeamViewer, VMware, Hyper-V, PowerShell — [features](https://www.royalapps.com/ts/win/features)
- Tabby: SSH2, Telnet, serial, local shells (PowerShell, WSL, Git-Bash, Cygwin, MSYS2, cmd), X11 and port forwarding, Zmodem; SFTP only via plugin; web app variant — [README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md)
- WindTerm: SSH v2, Telnet, raw TCP, serial, shell, tmux integration, SFTP, SCP, XModem/YModem/ZModem; Mosh, Rlogin, FTP, FTPS planned for v2.x (not delivered in 2.7.0 by README) — [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md)
- Electerm: SSH, SFTP, FTP, Telnet, serial, RDP (ironrdp-wasm), VNC (noVNC), Spice — [repo](https://api.github.com/repos/electerm/electerm), [package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json)
- XPipe: SSH, RDP, VNC, Docker/Podman/LXD/incus, Kubernetes, Proxmox/Hyper-V/KVM/VMware, Tailscale/Netbird/Teleport, AWS/Hetzner, WSL/Cygwin/MSYS2, PowerShell remote — [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md)
- Termix: SSH, RDP, VNC, Telnet, file manager, Docker, tunnels, Kubernetes plugin — [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md)
- WinSCP: SFTP/SCP/FTP(S) (background) plus WebDAV, S3, HTTP evident from changelog — [history](https://winscp.net/eng/docs/history)
- Remmina: RDP (with AVD, WebAuthn), SPICE, SSH, VNC — [changelog](https://gitlab.com/Remmina/Remmina/-/raw/master/CHANGELOG.md)
- Guacamole: VNC, RDP, SSH, telnet (browser gateway; mentioned in release notes only) — [releases](https://guacamole.apache.org/releases/)

### Inferences
- Table: protocols are the clearest split between "terminal" and "manager" products; a Windows MobaXterm-class design needs RDP+VNC either hosted (MobaXterm, Royal TS) or by launching mstsc (typical in Win32 managers; unverified).
- Cloud storage (S3) and WebDAV appear only in WinSCP and AnySCP among the products researched; Kubernetes/Docker exec only in XPipe and Termix (plugin).

### Gaps
- Full protocol rows for SecureCRT, KiTTY, SuperPuTTY, mRemoteNG (background: RDP, VNC, SSH, Telnet, rlogin, ICA, HTTP), 1Remote, Snowflake: not retrieved.
- Exact Mosh support for any product except Termius's changelog hint.

---

## 3. SSH feature coverage

### Takeaway
Jump hosts, agent forwarding, local/remote/dynamic forwarding, SSH key auth and keyboard-interactive are table stakes. 2025-26 differentiators are SSH certificates, FIDO2 security keys and post-quantum algorithms. Termius made host chains, agent forwarding and SSH certificates free in 2025-26, which signals these are now baseline expectations.

### Cited Findings
- MobaXterm: graphical SSH tunnel manager (Home: 2 tunnels), SSH gateway/jump host, master-password credential store — [download](https://mobaxterm.mobatek.net/download.html), [features](https://mobaxterm.mobatek.net/features.html). Bundled ssh-agent.exe exists (an Avast false-positive forum thread names it) — [Tom's Hardware forum](https://forums.tomshardware.com/threads/avast-shows-weve-blocked-ssh-agent-exe-because-it-was-infected-with-idp-generic.3877372)
- Bitvise: local/remote (server-side) forwarding, SOCKS/HTTP-CONNECT, GSSAPI/Kerberos, keep-alive and key-exchange timeouts, auto-reconnect, post-quantum signature MLDSA44_Ed25519, FIPS mode switch — [client](https://bitvise.com/ssh-client), [history](https://bitvise.com/ssh-client-version-history)
- PuTTY: ML-KEM (0.83), NTRU Prime (0.78+), SSH CA/certificate config (0.84 fix), Pageant is its agent, pre-connect command (0.84) — [changes](https://www.chiark.greenend.org.uk/~sgtatham/putty/changes.html)
- Xshell: per-session OpenSSH certificates (2026-11-11), Xagent — [what's new](https://www.netsarang.com/en/whats-new/?product=xshell)
- Termius: SSH certificates (free since 9.34.8, Dec 2025; Pro-only since 2022), FIDO2 in SSH ID (9.38.1, May 2026; on Starter since April 2025), host chains incl. at group level, agent forwarding, proxy, Mosh, 1Password passkeys in SSH ID — [changelog](https://docs.termius.com/changelog)
- Tabby: port forwarding, X11, automatic jump hosts, agent forwarding including Pageant and the Windows native OpenSSH agent, login scripts, encrypted container for secrets — [README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md)
- WindTerm: ControlMaster, ProxyCommand/ProxyJump, agent and agent forwarding, X11, local/remote/dynamic forwarding, keyboard-interactive; GSSAPI postponed — [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md)
- Electerm: loads ssh-config via `ssh-config-loader` (import of `~/.ssh/config` style data) — [package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json)
- Remmina: WebAuthn/FIDO2 passthrough for RDP; SSH tunnel close races fixed — [changelog](https://gitlab.com/Remmina/Remmina/-/raw/master/CHANGELOG.md)
- Tailscale SSH: identity-based auth without keys, check-mode MFA, session recording — [docs](https://tailscale.com/kb/1193/tailscale-ssh). Teleport: short-lived certificates, RBAC, recording — [docs](https://goteleport.com/docs/connect-your-client/tsh/)
- Windows-specific security risks seen in 2026 clients: PuTTY Pageant use-after-free (0.85), Bitvise pre-host-key-trust protocol bugs (9.67), SecureCRT crash on malformed key-exchange packet (9.7.4), WinSCP URL-handler RCE (6.7.1) — sources above.

### Inferences
- SSH-protocol parsing before host-key trust is where 2026 vendors found bugs (Bitvise, PuTTY, SecureCRT); a new client built on a vetted library (russh, SSH.NET, libssh2) or fuzzed own stack should plan for this.
- Handling of URL/protocol handlers and DLL search order (WinSCP, MobaXterm) is a Windows-specific attack surface independent of the SSH stack.

### Gaps
- Per-product matrix for: ProxyJump support in Bitvise/PuTTY (PuTTY has proxy-command only, unverified), `~/.ssh/config` import (verified only Electerm library and WindTerm ProxyJump), known_hosts handling, Windows Hello and 1Password agent integration (only Termius 1Password passkeys confirmed), session multiplexing (only WindTerm ControlMaster confirmed), Pageant/OpenSSH-agent in MobaXterm/Xshell/SecureCRT.

---

## 4. Session-management features

### Takeaway
Folder tree, saved credentials with a master password, quick connect and search are universal. Credential-vault design splits into three models: local master-password file (MobaXterm, Royal TS, Tabby), cloud-synced end-user vault (Termius), and self-hosted or git-synced vault (XPipe, Termix). Team sharing is the main commercial differentiator.

### Cited Findings
- MobaXterm: sessions auto-saved in left sidebar; passwords protected by master password; custom session icons up to 64 — [features](https://mobaxterm.mobatek.net/features.html), [Home page](https://mobaxterm.mobatek.net/download-home-edition.html)
- Royal TS: documents with folder-inherited credentials, credential references by name so documents can be shared without secrets, encrypted/password-protected documents, dynamic credentials, LastPass/KeePass integration — [features](https://www.royalapps.com/ts/win/features)
- Termius: local vault on free; personal cloud vault, sync, logs on Pro; shared team vault and real-time collaboration on Team; multiple vaults with granular access on Business — [pricing](https://termius.com/pricing)
- WindTerm: session tree, command palette, sync input, search, session logging — [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md)
- XPipe: hierarchical categories, vault sync through a self-hosted git repo, team vaults with RBAC (XPipe 24 blog) — [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md), [blog](https://xpipe.io/blog)
- Termix: nested folders, tags, bulk edit, import/export, Quick Connect, reusable credentials, sharing at four access levels (connect/view/edit/manage), per-user encryption of secrets, audit log, offline desktop copy sync — [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md)
- Tabby: integrated encrypted container for SSH secrets and config; portable mode via `data` folder — [README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md)
- RDM: single-user free tier; paid per named user with centralised vaults (details not retrieved) — [pricing via search](https://devolutions.net/pricing/)

### Inferences
- Encryption algorithms are not documented in any fetched page (key derivation, cipher); a design needs to choose them itself (DPAPI vs master-password KDF is the main fork). Unverified.
- Per-session colours, import from other tools (e.g. PuTTY registry, MobaXterm .mxtsessions, RDCMan) were not confirmed from sources except mRemoteNG's RDC Manager import fix in a 2019 release — [mRemoteNG v1.76.20](https://api.github.com/repos/mRemoteNG/mRemoteNG/releases/latest).

### Gaps
- Vault encryption schemes, import/export format lists, per-session colour support, tag support per product: not found in primary sources.

---

## 5. Productivity features

### Takeaway
The MobaXterm-defining combo is a terminal-attached SFTP sidebar, drag-and-drop, remote-edit-with-auto-upload, multi-exec and a bundled X server; most competitors cover it only partly. Bitvise offers a unique SFTP-drive mount and scriptable CLI tools. Remote monitoring bars are not documented in any fetched feature page except Royal TS's Performance View.

### Cited Findings
- MobaXterm: SFTP sidebar opens automatically on SSH login with drag and drop; MobaTextEditor for double-click remote edit; multi-execution; macros (4 on Home); syntax highlighting; MobApt packages; embedded servers — [features](https://mobaxterm.mobatek.net/features.html), [download](https://mobaxterm.mobatek.net/download.html). A Notepad++ integration exists (CVE-2026-25866 describes it) — [NVD](https://nvd.nist.gov/vuln/detail/CVE-2026-25866)
- Bitvise: SFTP resume, mirroring, SFTP drive (WinFsp), scriptable CLI (`sftpc`, `stermc`, `stnlc`), terminal recording — [client](https://bitvise.com/ssh-client)
- WindTerm: explorer pane, sync input, command palette, auto-completion, split views, local file manager, session logging, tmux integration — [README](https://raw.githubusercontent.com/kingToolbox/WindTerm/master/README.md)
- Tabby: split panes, Quake console, notifications on process completion, Zmodem file transfer, plugins, login scripts — [README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md)
- XPipe: edit remote files with local programs, sudo elevation in file browser, tabbed multi-system transfers, reusable scripts on the remote PATH, one-click service tunnelling — [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md)
- Royal TS: Performance View, Windows Events/Services/Processes tools, PowerShell module — [features](https://www.royalapps.com/ts/win/features)
- Termius: snippets automation, session logs (Pro), shared session logs (Team), autocomplete — [pricing](https://termius.com/pricing)
- Xshell: Quick Command buttons, Local Shell, Xagent — [what's new](https://www.netsarang.com/en/whats-new/?product=xshell)
- Remmina: SSH layout splitting, clipboard file transfer in RDP — [changelog](https://gitlab.com/Remmina/Remmina/-/raw/master/CHANGELOG.md)
- Termix: command palette, snippets, tunnels, Docker and host metrics plugins, split screen, alerts — [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md)

### Inferences
- "SFTP browser following the terminal's cwd" is not documented explicitly for any product in the fetched pages; MobaXterm's sidebar is the known example (unverified background: it follows cwd through a hidden shell hook). Needs a hands-on check.
- A remote-monitoring bar (CPU/RAM) is a MobaXterm-style feature; XPipe and Termix (Host Metrics plugin) show the idea has spread to open source.

### Gaps
- Scripting/automation APIs, port scanners/network tools, macro engines per product: only MobaXterm's tool list and Bitvise's CLIs verified.

---

## 6. AI and coding-agent features (2025-2026)

### Takeaway
AI is mostly additive and optional: command generation and snippet generation (Termius, 2024), an approve-before-apply AI plugin (Termix), an MCP server (XPipe) and, in XPipe 25 pre-releases, terminal integration for agent harnesses. Conflicting reports exist for Termius's "AI agent".

### Cited Findings
- Termius: Starter plan includes "AI-powered autocomplete" — [pricing](https://termius.com/pricing). Changelog shows AI items only for Autocomplete (text to shell command, 9.9.0, 2024; snippet generation, 8.10.4, 2024) and no agent — [changelog](https://docs.termius.com/changelog). A search summary referred to a beta "AI Agent" ([termai.sh](https://termai.sh/blog/termius-free-vs-paid)) while another vendor (TermAI, admitted competitor) says no built-in AI as of June 2026 ([termai.sh/compare](https://termai.sh/compare)); neither is reliable.
- XPipe: integrated MCP server that can be enabled so AI agents use its features — [README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md). XPipe 25 pre-releases (xpipe-ptb) reportedly integrate Claude Code, Codex CLI and GitHub Copilot CLI into the terminal — [newreleases.io](https://newreleases.io/project/github/xpipe-io/xpipe-ptb/release/25.0-4) (search summary; unconfirmed)
- Termix: AI Assistant plugin in `-full` image and desktop builds; reads your setup and proposes changes for approval — [README](https://raw.githubusercontent.com/Termix-SSH/Termix/main/README.md)
- Tabby: no AI feature in the README; electerm package.json shows no AI dependency (as of the fetched file) — [Tabby README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md), [electerm package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json)

### Inferences
- The leading pattern in 2026 is not an in-app chatbot but making the client an MCP/tool surface for external agents (XPipe), plus approve-before-apply configuration (Termix).

### Gaps
- No AI features found for MobaXterm, Bitvise, SecureCRT, Xshell, Royal TS, RDM, WinSCP, WindTerm. Devolutions' AI strategy not searched.

---

## 7. MobaXterm and Bitvise: complaints, praise, why people switch

### Takeaway
Direct, primary user-complaint evidence is thin in what I could retrieve; no Reddit/HN threads surfaced. The verifiable MobaXterm negatives are the Home-edition caps, a cluster of 2026 DLL/search-path CVEs and AV false positives; for Bitvise the verifiable negatives are Windows-only scope, no tabbed session manager as a product category gap (inferred), and security advisories in 2026 releases. Praise: MobaXterm as a "Swiss army knife"; Bitvise free and strong on SFTP/tunnelling.

### Cited Findings
- MobaXterm praise: "tried almost every proposed alternative, none come close"; "SWISS ARMY KNIFE for an IT guy" (AlternativeTo/Capterra reviewers). Complaints: price ("would pay for it, if it wasn't 70 dollars a year"), "graphic interface is very bad" — [AlternativeTo](https://alternativeto.net/software/mobaxterm/), [Capterra](https://capterra.com/p/209929/MobaXTerm/reviews/). Note: Mobatek's page says "$69 or EUR 49 per user" without stating a period; the "a year" is a commenter's claim. Only Remmina and mRemoteNG were called "truly replacement" by one commenter.
- MobaXterm Home limits (12 sessions, 2 tunnels, 4 macros, 360 s daemon cap) are a stated reason for paying or leaving — [download](https://mobaxterm.mobatek.net/download.html)
- Antivirus false positives on MobaXterm's bundled `ssh-agent.exe` (Avast) — [forum thread](https://forums.tomshardware.com/threads/avast-shows-weve-blocked-ssh-agent-exe-because-it-was-infected-with-idp-generic.3877372); a guide also names MoTTY.exe as a process users kill for high CPU/memory — [WindowsReport](https://windowsreport.com/motty-exe/). Root cause unconfirmed.
- MobaXterm security history: four 2026 advisories listed in Q1 (NVD, INCIBE).
- Bitvise: AlternativeTo recommendations pair it with Xshell/Tabby/Solar-PuTTY for tabs, session management, scripts; these are listing blurbs not complaints — [AlternativeTo](https://alternativeto.net/software/tunnelier-bitvise/), [Comparitech](https://www.comparitech.com/net-admin/best-putty-alternatives-ssh-clients/)
- Bitvise security record 2026: 9.67 fixed bugs including some before host-key trust; 9.66 fixed WinFsp CVE-2026-7162; 9.67 stricter checks broke some SFTP servers (AIX, Diplomat MFT), fixed in 9.69 — [version history](https://bitvise.com/ssh-client-version-history)
- Bitvise also has an official security page — [Bitvise security](https://bitvise.com/security) (not fetched).

### Inferences
- Why people leave MobaXterm (inference from the above, not user polls): Home caps, Windows-only, Pro price, security/AV friction, closed source; why they stay: single integrated bundle with X server.
- Why people leave Bitvise (inference): lacks an integrated multi-session manager, multi-protocol tabs and X server; its strengths are the free licence, SFTP drive and CLI tools.

### Gaps
- Real user discussions (Reddit r/sysadmin etc., HN) were not retrieved; performance complaints (memory, startup, X server issues) for MobaXterm and any complaint set for Bitvise remain unverified.

---

## 8. Table stakes versus differentiators

### Takeaway
(Synthesis; each bullet rests on the cited findings in sections 1-6.)

**Table stakes (present in nearly every product reviewed)**
- SSH2 with password, public-key and keyboard-interactive login; SFTP file transfer.
- Saved sessions in a folder tree with stored credentials behind a master password or vault; quick connect and search.
- Local, remote and dynamic (SOCKS) port forwarding; jump host / host chaining; agent forwarding (Termius made chains and forwarding free in 2026, Tabby, WindTerm, MobaXterm).
- Tabs and split panes; themes; session logging.
- Telnet and serial for the terminal tools; Windows 11 support with 64-bit native builds; portable/zip distribution for the Windows tools (MobaXterm, Tabby, XPipe, PuTTY).
- Regular security patching (all active products released fixes in Q3-Q4 2026).

**Common but not universal**
- Drag-and-drop SFTP panel beside the terminal (MobaXterm, WindTerm explorer pane, XPipe file browser, Xftp, Termix).
- Multi-exec / sync input (MobaXterm, WindTerm).
- Snippets/macros (MobaXterm, Termius, Xshell Quick Commands, Termix).
- RDP/VNC in the same tool (MobaXterm, Royal TS, RDM, mRemoteNG, 1Remote, Electerm, XPipe, Termix).
- Cloud/team vault with RBAC (Termius Team/Business, RDM, Royal Server, XPipe team vaults, Termix sharing).

**Rare differentiators**
- Bundled X server with auto-forwarding (MobaXterm; Xmanager sold separately by NetSarang).
- Windows-native SFTP drive mount (Bitvise via WinFsp) and scriptable CLI siblings (`sftpc`, `stermc`, `stnlc`).
- SSH certificates and FIDO2 keys in the UI (Termius, Xshell certificates, PuTTY CA support); post-quantum KEX (PuTTY ML-KEM) and signatures (Bitvise MLDSA44_Ed25519).
- Mosh (Termius), ControlMaster multiplexing (WindTerm), tmux integration (WindTerm).
- Infrastructure discovery: containers, Kubernetes, hypervisors, cloud, Tailscale/Teleport integration (XPipe, Termix).
- MCP server or agent-harness integration (XPipe); AI command/snippet generation (Termius, Termix plugin).
- Self-hosted web gateway (Guacamole, Termix, Tabby web app); identity-based access without keys (Tailscale SSH) and certificate-based access (Teleport).
- Branded/customised builds (MobaXterm Pro Customizer).

### Inferences
- A native Windows client can differentiate by combining what no single product has: Bitvise-grade protocol hygiene and SFTP drive, MobaXterm's SFTP-sidebar/X-server ergonomics, Termius-grade modern auth (certificates, FIDO2, host chains) and an MCP surface, while avoiding Electron memory use (competitors repeatedly market against Electron memory, though the figures are their own claims).

### Gaps
- Table-stakes claims for SecureCRT, KiTTY, SuperPuTTY and RDM rest on background knowledge and category norms rather than fetched pages.
