# Agents and Post-Quantum SSH Redraw the Terminal Map

As of December 2026 the field splits into three markets that overlap without merging, and no single product covers all three natively on Windows. **The first is remote-client suites.** MobaXterm and Bitvise still define what an integrated Windows remote client is. Both shipped security fixes in the second half of 2026, and MobaXterm's free edition stays capped at 12 sessions and 2 tunnels. **The second is fast terminals, which have largely left Windows behind.** Ghostty dropped its Windows GUI roadmap in October 2026, kitty has no Windows build, and WezTerm has not tagged a release since February 2024. That leaves Windows Terminal as the reference, and it carries the highest measured idle CPU cost. **The third is agent-aware terminals.** They are converging on a status escape sequence (OSC 7501, published October 2026), hook installers and remote sessions that survive disconnects. Microsoft's own Intelligent Terminal is the direct Windows competitor, and most agent-first apps are Mac-only. For a native, NativeAOT-compiled "darkminal", the table stakes are clear: SSH with a vault-backed session tree, SFTP, forwarding and jump hosts, plus kitty-class terminal protocols. The openings are persistent remote sessions that do not need tmux, agent status across local and SSH panes, and low idle cost. **On the library side, no .NET SSH library today avoids third-party dependencies.** SSH.NET and Tmds.Ssh both ship BouncyCastle, and .NET 10 lacks X25519, Ed25519, raw ChaCha20 and Poly1305, AES-CTR, bcrypt-pbkdf and Argon2. Its ML-KEM works only on OpenSSL 3.5+ and Windows Insider builds. A BCL-only (built-in .NET libraries only) "Remote" module therefore has to hand-write about six cryptographic primitives. It must also ship strict key exchange, hybrid post-quantum key exchange and bounded parsing from day one, because 2026's client bugs cluster in the code that runs before the host key is trusted.

## MobaXterm's moat is the bundle, not the protocol

### Commercial incumbents ship fast and patch often

The commercial field is split between Windows-only incumbents and cross-platform newcomers that sync to the cloud. **MobaXterm** remains the benchmark for "everything in one window". It offers SSH, Telnet, Rlogin, RDP, VNC, XDMCP, FTP, SFTP and serial sessions. An SFTP browser opens automatically beside each SSH login, and the bundle also includes a bundled X.org X server, multi-execution, a graphical tunnel manager, macros, a master-password store and a double-click remote editor ([Mobatek features](https://mobaxterm.mobatek.net/features.html)). Professional costs **$69 or EUR 49 per user**. Home is free but limited to **12 sessions, 2 SSH tunnels, 4 macros and network daemons that stop after 360 seconds** ([Mobatek download](https://mobaxterm.mobatek.net/download.html)). Version 26.6 (2026-10-25) added a 64-bit RDP engine ([Home Edition page](https://mobaxterm.mobatek.net/download-home-edition.html)). Its 2026 security record shows a Windows-specific weakness rather than a protocol one: four advisories were for **local code execution through DLL search paths or missing integrity checks**, including CVE-2026-6421 and CVE-2026-11879 ([NVD](https://nvd.nist.gov/vuln/detail/CVE-2026-6421), [INCIBE](https://www.incibe.es/en/incibe-cert/early-warning/vulnerabilities/CVE-2026-11879)).

**Bitvise SSH Client** stands at the other pole. It is free for any use, closed source and Windows-only, and it is strong on protocol hygiene and file transfer rather than breadth. Its strengths are SFTP with resume and mirroring, an SFTP drive mount (through the WinFsp file-system driver), the scriptable command-line siblings `sftpc`, `stermc` and `stnlc`, SOCKS and HTTP CONNECT proxying, GSSAPI/Kerberos, automatic reconnect and session recording ([Bitvise SSH Client](https://bitvise.com/ssh-client)). Its November 2026 releases show the pressure every SSH implementer is under. Release 9.67 fixed protocol and key-handling bugs, "some of which could affect connections before the host key is trusted". It also added the hybrid post-quantum signature MLDSA44_Ed25519 and turned compression off by default. Release 9.69 then had to relax stricter checks that had broken AIX and Diplomat MFT SFTP servers ([Bitvise version history](https://bitvise.com/ssh-client-version-history)). Both lessons transfer directly to a new client: harden the code that runs before trust, and test against odd servers before tightening validation.

The rest of the commercial tier fills specific niches. **PuTTY 0.85** (2026-08-16) fixed a remotely triggerable use-after-free in Pageant and buffer overflows with encrypt-then-MAC modes. Release 0.83 had added ML-KEM key exchange ([PuTTY changes](https://www.chiark.greenend.org.uk/~sgtatham/putty/changes.html)). **SecureCRT 9.7.4** (2026-11-03) fixed a crash on a malformed key-exchange packet across Windows, macOS and Linux ([VanDyke history](https://www.vandyke.com/products/securecrt/history.txt)). **Xshell** sells perpetual licences at $119, or $139 bundled with Xftp, and sells its X server separately in a $399 suite ([NetSarang pricing](https://www.netsarang.com/en/xshell-pricing/)). In October and November 2026 it added per-session OpenSSH certificates and a local shell running through Windows ConPTY ([NetSarang what's new](https://www.netsarang.com/en/whats-new/?product=xshell)). **Termius** is the cloud-vault model. Starter is free, Pro is $10/month, Team $20/seat and Business $30/seat ([Termius pricing](https://termius.com/pricing)). Its desktop app runs on Electron 43. Version 10.1.0 (September 2026) made proxies, agent forwarding, host chains and serial free, and SSH certificates have been free since December 2025 ([Termius changelog](https://docs.termius.com/changelog)). **Royal TS** and **Devolutions Remote Desktop Manager** are connection managers rather than terminals. Royal TS covers RDP, SSH, VNC, Hyper-V, VMware and PowerShell, with credentials inherited from folders and KeePass integration ([Royal TS features](https://www.royalapps.com/ts/win/features)). **WinSCP 6.7.1** (2026-11-11) closed a remote-code-execution path through its handlers for clicked URLs ([WinSCP history](https://winscp.net/eng/docs/history)). That is another Windows attack surface that sits outside the SSH stack itself. Identity-based access is a separate model. Tailscale SSH replaces SSH keys with node identity and adds multi-factor check mode and session recording, but its server runs only on Linux and macOS ([Tailscale SSH](https://tailscale.com/kb/1193/tailscale-ssh)).

### Open source is mostly Electron, Java or Tauri, and partly dormant

| Project | Licence | Stars (2026-12) | Stack | Status | Source |
|---|---|---|---|---|---|
| Tabby | MIT | 75,746 | TypeScript | v1.0.238, 2026-10-07; active | [GitHub API](https://api.github.com/repos/Eugeny/tabby) |
| WindTerm | partly Apache-2.0 | 32,837 | C | last push 2025-03-11; dormant | [GitHub API](https://api.github.com/repos/kingToolbox/WindTerm) |
| Electerm | MIT | 15,801 | JavaScript / Electron 44 | active | [package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json) |
| XPipe | Apache-2.0 open core | 14,680 | Java | 24.14, 2026-12-02 | [GitHub API](https://api.github.com/repos/xpipe-io/xpipe) |
| mRemoteNG | GPL-2.0 | 11,260 | C# | nightlies to 2026-11 | [GitHub API](https://api.github.com/repos/mRemoteNG/mRemoteNG) |
| 1Remote | GPL-3.0 | 6,184 | C# (.NET 9/10/11) | 1.3.1, 2026-10-16 | [release](https://api.github.com/repos/1Remote/1Remote/releases/latest) |

The open-source projects that ship SSH all bought their SSH stack rather than writing it. Tabby imports **russh**, a Rust library ([ssh.ts](https://raw.githubusercontent.com/Eugeny/tabby/master/tabby-ssh/src/session/ssh.ts)). Electerm depends on a fork of Node's **ssh2**, uses `ironrdp-wasm` for RDP and noVNC for VNC ([package.json](https://raw.githubusercontent.com/electerm/electerm/master/package.json)). XPipe does not emulate a terminal at all. It launches your own terminal and orchestrates connections to SSH, containers, Kubernetes, hypervisors and Tailscale/Teleport, and it exposes an **MCP server** so external agents can use its features ([XPipe README](https://raw.githubusercontent.com/xpipe-io/xpipe/master/README.md)). The notes found **no open-source project that matches MobaXterm's Windows bundle** of X server, SFTP sidebar and multi-exec. The closest is WindTerm, which is dormant. The two C# managers, mRemoteNG and 1Remote, are connection launchers with GPL licences, so a permissively licensed framework cannot reuse their code.

### Table stakes are now broad, and auth modernity is the new line

Across the products reviewed, the following are baseline:

- SSH2 with password, public-key and keyboard-interactive login.
- SFTP.
- A folder tree of saved sessions behind a master-password vault.
- Local, remote and dynamic forwarding.
- Jump-host chains and agent forwarding.
- Tabs, splits and session logging.
- Telnet and serial.

Termius moving host chains and agent forwarding into its free tier in 2026 is the clearest signal of that ([Termius changelog](https://docs.termius.com/changelog)). The 2025–26 dividing line is **modern authentication**. Termius and Xshell offer SSH certificates, Termius offers FIDO2 security keys, PuTTY offers ML-KEM key exchange, and Bitvise offers hybrid ML-DSA signatures. **Rare differentiators** include:

- MobaXterm's bundled X server.
- Bitvise's SFTP drive mount and its command-line tools.
- Mosh, in Termius.
- ControlMaster connection reuse and tmux integration, in WindTerm.
- Infrastructure discovery, in XPipe and Termix.
- An MCP surface for agents, in XPipe.

Direct user-complaint evidence is thin, because no Reddit or Hacker News threads were retrieved. The reasons people leave MobaXterm are therefore inferred from verifiable facts: the Home caps, Windows-only scope, the price, the 2026 DLL-loading advisories, antivirus false positives on its bundled `ssh-agent.exe`, and closed source. Reviewers who stay still call it a "Swiss army knife" that no alternative matches ([AlternativeTo](https://alternativeto.net/software/mobaxterm/)).

## Windows is the neglected platform among fast terminals

### The GPU terminal field has moved away from Windows

The fast native terminals split cleanly by platform. **Ghostty 1.4.0** (2026-10-27) "decided to drop any roadmap for Windows support in the Ghostty GUI". It also ships **libghostty-vt**, a terminal-emulation core with a C API that is CI-tested on Windows, which the release notes say has been adopted by "dozens" of terminals. Its API can still break before a 1.0 tag ([Ghostty 1.4.0](https://ghostty.org/docs/install/release-notes/1-4-0)). **kitty** (v0.51.1, 2026-11-23) targets Linux, macOS and the BSDs only ([LWN](https://lwn.net/Articles/1080821/)). **WezTerm** runs natively on Windows, but its latest tagged release is **2024-02-03** ([releases API](https://api.github.com/repos/wezterm/wezterm/releases/latest)). A community fork released in October 2026, citing upstream as "a spare time project" ([fork](https://github.com/0x1b2c/wezterm)). **Alacritty** v0.17.0 runs on Windows through ConPTY but deliberately has no tabs or splits ([README](https://raw.githubusercontent.com/alacritty/alacritty/master/README.md)). **Rio** and **Contour** run natively on Windows. Contour 0.8 reports plain-text throughput rising from 166.6 to 310.9 MiB/s on its own benchmark ([Contour release](https://api.github.com/repos/contour-terminal/contour/releases/latest)). **Hyper's repository was archived on 2026-11-04** ([GitHub](https://github.com/vercel/hyper)). **Warp** open-sourced its Rust client under AGPL-3.0 in late April 2026 and ships x64 and ARM64 Windows installers. It is venture-funded and centred on its Oz agent platform, which remains closed source ([Warp blog](https://www.warp.dev/blog/warp-is-now-open-source)).

That leaves **Windows Terminal** (105,607 stars, MIT, C++) as the reference. Version 1.25 added native kitty keyboard protocol support and re-enabled profile-guided optimisation, which is estimated to raise I/O throughput by 10–20% ([1.25 blog](https://devblogs.microsoft.com/commandline/windows-terminal-preview-1-25-release/)). The 1.26 preview adds early workspaces and OSC 777 desktop notifications ([releases](https://github.com/microsoft/terminal/releases)). Its renderer, AtlasEngine, rasterises glyphs with DirectWrite/Direct2D and composes them from an atlas with a Direct3D shader ([PR #11623](https://github.com/microsoft/terminal/pull/11623)). That is the obvious model for a Direct2D-based framework.

### Remote features converge on a helper binary over the existing SSH channel

Every serious 2026 terminal solves the same four remote problems:

- getting a correct terminfo description onto the remote host,
- injecting shell integration,
- moving files,
- surviving disconnects.

The solutions have converged. **Warp** installs a small `remote-server` under the user's home over the existing SSH connection. It opens no ports and needs no root, and it requires Linux or macOS with glibc 2.31+ ([Warp SSH docs](https://docs.warp.dev/terminal/warpify/ssh)). **Wave** installs `wsh` and an optional Go job manager. Its "durable sessions" keep the shell alive and buffer output while Wave is disconnected, then reconnect automatically, all over the existing SSH connection ([Wave durable sessions](https://docs.waveterm.dev/durable-sessions)). **Zed** and **VS Code** run headless servers on the remote ([Zed remote](https://zed.dev/docs/remote-development), [VS Code Remote-SSH](https://code.visualstudio.com/docs/remote/ssh)). **WezTerm**'s SSH domains run its own multiplexer on the remote ([WezTerm multiplexing](https://wezterm.org/multiplexing.html)). For terminfo, the answer is the same everywhere: copy the terminal's entry to the remote, or fall back to `xterm-256color`. kitty sends a compressed tarball over the terminal stream itself ([ssh kitten](https://sw.kovidgoyal.net/kitty/kittens/ssh/)), and Ghostty 1.4 added a `ghostty +ssh` wrapper with that fallback ([Ghostty 1.4.0](https://ghostty.org/docs/install/release-notes/1-4-0)). kitty's `transfer` kitten is the only file-transfer protocol that runs inside the terminal stream and works through nested SSH and serial links ([transfer kitten](https://sw.kovidgoyal.net/kitty/kittens/transfer/)).

### Persistence without tmux is where GUI clients are heading

Session persistence comes in three tiers:

- **Roaming transports.** Mosh syncs screen state over UDP. Eternal Terminal (ET) resumes the session over its own TCP connection.
- **Session keepers that leave panes to the local terminal.** shpool, zmx and dtach keep the shell alive without drawing panes themselves.
- **Full multiplexers.** tmux and Zellij manage both sessions and panes.

**Mosh is effectively in maintenance mode.** Its latest release is 1.4.0 from **2022-10-27**, with sparse commits since ([releases API](https://api.github.com/repos/mobile-shell/mosh/releases)). It has no native Windows executable and depends on AES-OCB3 and a `mosh-server` on the remote ([mosh.org](https://mosh.org/)). **ET 7.1.1** (2026-10-29) is maintained and claims tmux `-CC` support ([ET](https://eternalterminal.dev/)). tmux's **control mode** (`-CC`) is a text protocol: pane output arrives as `%output` lines and flow control uses `%pause` and `%continue`. It lets a GUI own the panes while tmux keeps the session, but the tmux wiki names only iTerm2 as a client ([tmux Control-Mode](https://github.com/tmux/tmux/wiki/Control-Mode)). WezTerm's implementation is partial and Ghostty has only a parser. **Zellij 0.46** now ships Windows MSI artifacts, a desktop terminal and a web client that uses authentication tokens ([v0.46.0](https://github.com/zellij-org/zellij/releases/tag/v0.46.0), [web client](https://zellij.dev/documentation/web-client.html)). The direction is clear: GUI terminals are building persistence in (Wave, WezTerm, VS Code) rather than telling users to run tmux.

### The 2026 protocol baseline is kitty keyboard, mode 2026 and the OSC family

The convergent set of terminal protocols is now well defined:

- **The kitty keyboard protocol.** It is supported by Windows Terminal, Alacritty, foot, Ghostty, iTerm2, Rio, Warp, WezTerm and xterm.js, and used by Vim, Neovim, Helix and fish ([kitty keyboard protocol](https://sw.kovidgoyal.net/kitty/keyboard-protocol/)).
- **Synchronized output (DEC mode 2026).** It is supported almost everywhere except VTE ([vt-extensions spec](https://raw.githubusercontent.com/contour-terminal/vt-extensions/master/synchronized-output.md)).
- **The common OSC (Operating System Command) escape sequences:**
  - OSC 7: current directory.
  - OSC 8: hyperlinks.
  - OSC 52: clipboard.
  - OSC 133: prompt and command marks, which Contour and Ghostty use for command blocks and tmux 3.8 exposes as hooks.

Images split between **kitty graphics** and **Sixel**. Ghostty 1.4 claims full coverage of the kitty graphics spec ([Ghostty 1.4.0](https://ghostty.org/docs/install/release-notes/1-4-0)), and Windows Terminal has had Sixel since 1.22 ([1.22 blog](https://devblogs.microsoft.com/commandline/windows-terminal-preview-1-22-release)). Grapheme clustering (mode 2027) remains fragmented. Jeff Quast's 2025 survey found terminals with similar capabilities often do not answer the query ([Quast](http://www.jeffquast.com/post/state-of-terminal-emulation-2025)). **Every feature that lets remote output touch local files or inject replies had a CVE in 2026.** Examples are iTerm2 3.7.9's command execution through the kitty image and drag-and-drop protocols, and kitty 0.51's symlink writes during file transfer ([iTerm2](https://iterm2.com/downloads.html), [kitty changelog](https://sw.kovidgoyal.net/kitty/changelog/)). Permission prompts are the standard mitigation.

On Windows, the local pseudo-terminal layer (ConPTY) is a constant source of friction. It always requests `win32-input-mode` (mode 9001) ([spec #4999](https://github.com/microsoft/terminal/blob/main/doc/specs/%234999%20-%20Improved%20keyboard%20handling%20in%20Conpty.md)). A 2026 issue reported that it did not forward proprietary OSC sequences, such as tab colour, to Windows Terminal ([issue report](https://claudeissues.com/issue/31123-feature-support-terminal-tab-color-escape-sequences-from-hooks-and-bash-tool-win)). No source states whether Sixel, OSC 8 or OSC 99 pass through it unchanged.

### Performance evidence is old, but it points at idle cost

The only rigorous Windows measurement is Chad Austin's 2024 test with a 240 Hz camera. Median keypress-to-pixel latency was **33 ms for conhost and MinTTY versus 62–67 ms for Alacritty, WezTerm and Windows Terminal**. Idle CPU, measured in cycles per second while focused, was about **2.4 million for Alacritty versus about 55 million for Windows Terminal**. Private memory after startup was 74 MB for Alacritty and 134 MB for WezTerm ([Chad Austin](https://chadaustin.me/2024/02/windows-terminal-latency/)). He later reported that Windows Terminal 1.19 roughly halved its latency. Everything else is vendor-reported. Ghostty 1.4 raised plain ASCII parsing from 128 to 725 MB/s and cut idle scrollback memory by 70–90% with compression ([Ghostty 1.4.0](https://ghostty.org/docs/install/release-notes/1-4-0)). Tabby's 1.0.238 release fixed several memory leaks typical of Electron apps ([Tabby release](https://api.github.com/repos/Eugeny/tabby/releases/latest)). *Inference:* idle cost and memory are where a lean NativeAOT terminal can measurably beat Windows Terminal and the Electron suites. Raw throughput is already a vendor arms race.

## Agent support converges on status sequences, hooks and sessions that survive disconnects

### Who ships agent support, and on which platform

By late 2026, two kinds of product had emerged. **Classic terminals added agent awareness:**

- **Warp** auto-detects Claude Code, Codex, Gemini CLI, OpenCode and others in a pane. It adds a rich input editor, inline review comments and remote control of a session from another device ([Warp CLI agents](https://docs.warp.dev/agent-platform/cli-agents/overview)).
- **Microsoft Intelligent Terminal** is an open-source fork of Windows Terminal, v0.1 on 2026-06-02 ([announcement](https://devblogs.microsoft.com/commandline/announcing-intelligent-terminal-version-0-1/)). It docks an agent pane for any agent that speaks the Agent Client Protocol (ACP). Its v0.3 (2026-11-04) added a sidebar with live agent status, attention dots, "Agents only" filtering, profiles created automatically for detected agent CLIs, and a "headless mode" that keeps tabs running after the window closes ([v0.3](https://devblogs.microsoft.com/commandline/?p=11802)).
- **iTerm2 3.7** installs Claude Code hooks, including on remote hosts through its SSH integration, and adds review "workgroups" ([iTerm2 integration](https://iterm2.com/claude-code-integration.html)).
- **kitty 0.50** shows agent status in its tab bar ([kitty changelog](https://sw.kovidgoyal.net/kitty/changelog/)).
- **Zed** runs `claude` or `codex` as "terminal threads" in a sidebar ([Zed blog](https://zed.dev/blog/terminal-threads)).

**New agent-first runtimes also appeared:** cmux, herdr and Paradev. **cmux** is macOS-only, built on libghostty and GPL-3.0 ([cmux README](https://raw.githubusercontent.com/manaflow-ai/cmux/main/README.md)). **herdr** is Rust and Apache-2.0, with 54.6k stars, and offers per-pane working/blocked/idle states, a background server that survives SSH drops, and a Windows beta ([herdr](https://github.com/herdrdev/herdr)). **Paradev**, formerly Superset, is macOS-first and its README says Windows is "not yet available" ([Paradev](https://github.com/superset-sh/superset)). Conductor and Sculptor are also Mac-first. Windows is the least-served platform, and Microsoft's own fork is now the direct competitor there.

The independent orchestrator niche is consolidating under first-party pressure. Vibe Kanban's README says it is "sunsetting" ([Vibe Kanban](https://github.com/BloopAI/vibe-kanban)), Crystal was reportedly deprecated, and Superset was renamed. Meanwhile **Claude Code** shipped an agent view, with a background supervisor, worktrees under `.claude/worktrees/` and `claude agents --json` ([agent view](https://code.claude.com/docs/en/agent-view.md)). It also shipped a desktop app with Local, Cloud, SSH and WSL modes ([Desktop docs](https://code.claude.com/docs/en/desktop.md)). The **Codex app** reached Windows on 2026-03-04 ([Codex Windows](https://developers.openai.com/codex/app/windows)). The practical consequence is that the agents now create their own git worktrees, so a terminal does not need to own worktree logic to host them safely.

### The integration ladder runs from escape sequences to proprietary APIs

The mechanisms rank naturally from most portable to most proprietary:

1. **Core terminal-protocol fidelity.** Agent CLIs need it: kitty keyboard protocol for Shift+Enter, bracketed paste, truecolor, synchronized output, focus events, mouse reporting and OSC 52.
2. **One-shot notification sequences.** BEL (the terminal bell), OSC 9, 99 and 777, OSC 9;4 for progress, and OSC 133 marks.
3. **OSC 7501, the Program Status Protocol.** Mitchell Hashimoto's revision 0.4 (2026-10-10) carries states `idle`, `working`, `blocked` (with kind `permission`, `question` or `auth`), `done` and `error`. Records are keyed by a hierarchical id, sequences are capped at 4096 bytes, and the spec includes explicit guidance to strip control characters and bidi overrides and to rate-limit notifications ([OSC 7501 spec](https://control-codes.page/proposals/osc-7501/)). **Claude Code has emitted it since v2.1.295, outside tmux** ([Claude Code terminal config](https://code.claude.com/docs/en/terminal-config)). kitty, Intelligent Terminal (shown "including over SSH") and libghostty-vt consume it, all within about five weeks of the spec.
4. **Agent detection by process name.**
5. **Hook installers for each agent.** Claude Code's hooks can call a `command`, an `http` endpoint or an `mcp_tool` ([hooks](https://code.claude.com/docs/en/hooks.md)). Codex has `notify` plus `hooks.json` ([Codex config](https://learn.chatgpt.com/docs/config-file/config-advanced)), and Gemini CLI has its own hook set ([Gemini hooks](https://geminicli.com/docs/hooks/)).
6. **Persistent sessions and resume.**
7. **Structured session channels.** These are `claude -p --output-format stream-json`, the JSON-RPC Codex app-server ([app-server](https://learn.chatgpt.com/docs/app-server)) and ACP. ACP's registry lists **56 agents**, of which Claude Code and Codex are reachable only through adapters ([ACP agents](https://agentclientprotocol.com/get-started/agents)).
8. **A command-line or socket surface, or an MCP server, that the terminal exposes to agents**, as cmux and herdr do.
9. **Optional review and worktree layers.**
10. **Claude's IDE lock-file protocol.** Its message format is only partly documented ([IDE integrations](https://code.claude.com/docs/en/ide-integrations.md)).
11. **Vendor relays.**

*Inference:* rungs 1–3 are agent-agnostic and give the most value per unit of effort. Rungs 4–5 cover the three main CLIs well, and rungs 7–8 separate "workspace" apps from "terminals with badges". ACP is only needed if darkminal wants to draw its own chat and diff UI instead of hosting the agent's own text interface.

**Over SSH, the terminal byte stream is the only channel guaranteed to exist.** OSC 7501, OSC 9/777 and BEL arrive through it without any setup on the remote. Hook installation on remote hosts, which iTerm2 and Warp both do, is the fragile fallback. tmux complicates this. Claude Code needs `allow-passthrough`, `focus-events` and `extended-keys` set inside tmux, and OSC 7501 status is not forwarded from inside tmux at all ([terminal config](https://code.claude.com/docs/en/terminal-config)). A client that hosts remote agents therefore needs its own persistent remote session (the herdr, Wave and Intelligent Terminal model) or a full understanding of tmux control mode.

### Windows pain points are concrete and fixable

The recurring Windows failures are reported by users rather than diagnosed by Anthropic:

- **Shift+Enter.** It works without setup only on Windows Terminal 1.25+ through the kitty keyboard protocol, and older versions cannot do it ([terminal config](https://code.claude.com/docs/en/terminal-config)).
- **Backspace read as `^H`.**
- **Garbled output or flicker through ConPTY**, reported in Claude Code issues filed between December 2025 and May 2026 ([issue 14599](https://claudeissues.com/issue/14599-bug-severe-rendering-issue-on-windows-white-input-bar-and-broken-output-conpty), [issue 60435](https://claudeissues.com/issue/60435-terminal-strobing-flickering-after-returning-from-session-selection-screen-windo)).

*Inference:* a terminal that implements the kitty keyboard protocol and applies synchronized-output frames atomically removes most of this class of bug for local sessions. **An in-process SSH client feeds the remote byte stream straight into darkminal's own terminal parser and bypasses ConPTY entirely.** That gives darkminal a structural advantage over Windows Terminal running `ssh.exe`, whose remote output passes through ConPTY. This advantage is an inference; no source measures it.

## A dependency-free .NET SSH client must hand-write six primitives

### No existing .NET library is BCL-only and complete

The live .NET options all fall short of "BCL-only and complete":

- **SSH.NET** (MIT, 2026.0.1 on 2026-11-14, 410.5 million NuGet downloads) supports ML-KEM and sntrup hybrids, ChaCha20-Poly1305, AES-GCM, certificates and SFTP. It still depends on **BouncyCastle 2.7.0** on .NET 10 ([NuGet](https://www.nuget.org/packages/SSH.NET)). Its 2026 advisories make a ready-made negative test list: an infinite loop when `RemotePacketSize=0`, unbounded reads during version exchange, SCP path traversal and missing collection-size validation ([releases](https://github.com/sshnet/SSH.NET/releases)). Release 2026.0.0 cut allocations for a 64 MB SFTP download from 197.8 MB to 4.8 MB, which shows where managed SSH loses performance.
- **Tmds.Ssh** (MIT, still 0.x) is async-first, uses Span to cut allocations, and defaults to a deliberately narrow algorithm set. It offers post-quantum hybrids and ECC key exchange, accepts only authenticated (AEAD) ciphers, has no finite-field Diffie-Hellman, no SCP, and makes zlib opt-in with a side-channel acknowledgment. It also depends on BouncyCastle, and its docs say nothing about NativeAOT ([Tmds.Ssh docs](https://tmds.github.io/Tmds.Ssh), [NuGet registration](https://api.nuget.org/v3/registration5-gz-semver2/tmds.ssh/index.json)).
- **Microsoft's dev-tunnels-ssh** has no SFTP, Ed25519 or ChaCha20 ([README](https://github.com/microsoft/dev-tunnels-ssh)).
- **Rebex** is fully managed but commercial, from $1,299 ([Rebex](https://www.rebex.net/ssh-pack/)).
- **russh** in Rust sets the feature bar: strict key exchange, the ext-info extension, certificates, hashed known_hosts, PuTTY PPK keys and Pageant on Windows ([russh](https://github.com/Eugeny/russh)).

*Inference:* both open-source .NET libraries need BouncyCastle for exactly the primitives .NET 10 lacks. The design space for a BCL-only, NativeAOT-clean client is genuinely open. Tmds.Ssh's secure-by-default policy, paired with an explicit legacy profile, is the right template.

### OpenSSH 10.6 defines what "modern" means

OpenSSH 10.6p2 (2026-11-05) is current ([release notes](https://www.openssh.org/releasenotes.html)). **`mlkem768x25519-sha256` has been the default key exchange since 10.0 (2025-04-09)**, and since 10.1 the client warns when a non-post-quantum key exchange is used. Release 10.6 adds the same warning to the server, and the warning is enabled by default. Default ciphers are chacha20-poly1305, AES-GCM and AES-CTR. Host-key algorithms put certificate variants first, then ed25519, ECDSA, security-key (`sk-*`) variants and `rsa-sha2-512/256`, plus the new hybrid `ssh-mldsa44-ed25519` ([ssh_config(5)](https://man.openbsd.org/ssh_config)). Client-relevant 10.x fixes include sftp/scp path validation, disconnecting peers that send non-key-exchange messages during a rekey (10.4), and disabling the LZ77 compression dictionary to stop a cross-channel plaintext-recovery attack (10.6).

Standardisation caught up in 2026:

| Document | Status (2026) |
|---|---|
| RFC 9941, sntrup761x25519-sha512 | Published April |
| RFC 9987, SSH agent protocol | Published May; Windows named pipes acknowledged |
| RFC 10042, ML-KEM hybrid key exchange | Published August |
| Strict key exchange (Terrapin fix) | Draft 03, in working-group last call |
| chacha20-poly1305 | Draft expired mid-process |

Sources: [sshm WG](https://datatracker.ietf.org/wg/sshm/documents/), [RFC 10042 text](https://datatracker.ietf.org/doc/draft-ietf-sshm-mlkem-hybrid-kex/), [RFC 9987 text](https://datatracker.ietf.org/doc/draft-ietf-sshm-ssh-agent/).

RFC 10042's wire details matter for implementers. The shared secret is HASH(K_PQ || K_CL) with fixed-length encodings rather than SSH's usual integer encoding (mpint), and hybrid messages can exceed SSH's baseline 32,768-byte payload limit. Strict key exchange requires that sequence numbers reset to zero after every NEWKEYS message and that the connection terminates on any non-key-exchange message during the initial exchange ([strict-kex draft](https://www.ietf.org/archive/id/draft-miller-sshm-strict-kex-01.txt)). Terrapin (CVE-2023-48795) affected chacha20-poly1305 and CBC with encrypt-then-MAC. At disclosure, at least 77% of internet servers offered a mode that could be exploited in practice ([terrapin-attack.com](https://terrapin-attack.com/)).

### The .NET 10 cryptography gap, primitive by primitive

| Primitive needed | .NET 10 BCL | Plan for a BCL-only client | Source |
|---|---|---|---|
| AES-GCM (`aes*-gcm@openssh.com`) | `AesGcm`, all desktop OSes | Use it; 4-byte fixed + 8-byte counter nonce, length as additional authenticated data | [cross-platform crypto](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) |
| AES-CTR | Missing (ECB/CBC/CFB only) | Build on `Aes` ECB, batching many counter blocks per call | same |
| ChaCha20 raw + Poly1305 | Missing (only the combined RFC 8439 AEAD) | Hand-write with Vector128/256; the OpenSSH variant needs a separate length cipher and its own tag construction | same; [chacha draft](https://www.ietf.org/archive/id/draft-josefsson-ssh-chacha20-poly1305-openssh-01.txt) |
| X25519 | Missing; `X25519DiffieHellman` arrives in .NET 11 | Hand-write RFC 7748 in constant time; switch to the BCL type when `IsSupported` | [.NET 11 libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries), [runtime#126206](https://github.com/dotnet/runtime/issues/126206) |
| Ed25519 | Missing in .NET 10 and 11 | Hand-write RFC 8032 (SHA-512 is in the BCL) | [runtime#14741](https://github.com/dotnet/runtime/issues/14741) |
| ML-KEM-768 | `MLKem`, only on OpenSSL 3.5+ and "Windows 11 Insiders"; no Apple | BCL where `IsSupported`, managed fallback elsewhere | [MLKem](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.mlkem), [platform table](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) |
| ECDH / ECDSA on P-256/384/521, RSA with SHA-2, HMAC-SHA1/2, SHA-2, PBKDF2 | Present on all platforms | Use them | [cross-platform crypto](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) |
| bcrypt_pbkdf (OpenSSH key files) | Missing (no Blowfish) | Hand-write eksblowfish | (inference; no BCL proposal found) |
| Argon2 + BLAKE2b (PuTTY PPK v3) | Missing | Hand-write | [PuTTY appendix C](https://putty.cs.utah.edu/0.84/htmldoc/AppendixC.html) |
| Finite-field DH (group14/16/18) | No type; `BigInteger.ModPow` is not constant-time | Legacy profile only | (inference) |
| sntrup761, ML-DSA-44+Ed25519 composite | Missing; composite unsupported on every platform | Defer | [platform table](https://learn.microsoft.com/en-us/dotnet/standard/security/cross-platform-cryptography) |

That makes **X25519, Ed25519, ChaCha20, Poly1305, bcrypt-pbkdf and Argon2/BLAKE2b** the mandatory hand-written set, with AES-CTR as a thin wrapper and ML-KEM as a strongly recommended managed fallback. The fallback matters because without it, macOS and retail Windows would negotiate only curve25519 and trip OpenSSH 10.x's non-post-quantum warnings (inference). All BCL cryptography is delegated to operating-system libraries, so a "core with no native imports" stays portable, and OpenSSL 3.5 becomes a deployment requirement on Linux for the BCL ML-KEM path.

### Throughput is a window-size problem, latency is a framing problem

OpenSSH's defaults set the baseline to match: **32 KiB packets and a 2 MiB channel window** ([channels.h](https://raw.githubusercontent.com/openssh/openssh-portable/master/channels.h)). Its SFTP client keeps **up to 64 requests of 32 KiB in flight**, matches replies by id, grows the in-flight count by one per reply, and adopts the server's sizes when it advertises `limits@openssh.com`, up to a 256 KiB maximum message ([sftp-client.c](https://raw.githubusercontent.com/openssh/openssh-portable/master/sftp-client.c), [sftp-common.h](https://raw.githubusercontent.com/openssh/openssh-portable/master/sftp-common.h)). *Inference:* a fixed window W caps throughput at about W/RTT, so 2 MiB at 100 ms is about 20 MiB/s. That is why HPN-SSH adjusts windows automatically ([PSC HPN-SSH](https://www.psc.edu/hpn-ssh-home/)). The window and the SFTP pipeline depth must therefore grow together. For interactive latency the rules are: set `NoDelay`, send one packet per keystroke with no allocation per packet, and use `ping@openssh.com` and server-alive probes for liveness ([OpenSSH PROTOCOL](https://raw.githubusercontent.com/openssh/openssh-portable/master/PROTOCOL)). No published benchmark compares AES-GCM with managed ChaCha20 in .NET. On CPUs with AES instructions, the operating-system-backed `AesGcm` should win (inference), so the preference order should depend on what the hardware offers.

### Security practice is mostly bounds-checking and refusing bad combinations

The 2023–26 incidents reduce to a short checklist:

1. Enable strict key exchange whenever the peer offers it, and refuse chacha20-poly1305 and CBC with encrypt-then-MAC without it ([Terrapin](https://terrapin-attack.com/)).
2. Cap every length that the remote side controls before allocating memory: the version banner, the KEXINIT message, packet lengths, channel packet sizes including zero, SFTP messages and name lists ([SSH.NET advisories](https://github.com/sshnet/SSH.NET/releases)).
3. Verify authentication tags in constant time before touching the payload.
4. Never hand-roll nonces for ECDSA. PuTTY's biased P-521 nonces (CVE-2024-31497) leaked private keys after about 60 signatures ([PuTTY advisory](https://www.chiark.greenend.org.uk/~sgtatham/putty/wishlist/vuln-p521-bias.html)). The BCL's `ECDsa` handles nonce generation, but a hand-written Ed25519 must follow RFC 8032 exactly.
5. Canonicalise and check containment for every path a server supplies during recursive transfers.
6. Keep compression off by default.
7. Never shell-expand ssh_config tokens without escaping them.
8. Treat GSSAPI as a late, optional feature. libssh's 2026 advisories include a GSSAPI authentication bypass and a client infinite loop on a rejected certificate ([libssh](https://www.libssh.org/security/advisories/CVE-2026-59849.txt), [Bugzilla](https://bugzilla.redhat.com/show_bug.cgi?id=2498184)).

The verification tools exist: `ssh-audit -c` audits clients, including Terrapin and post-quantum checks ([ssh-audit](https://github.com/jtesta/ssh-audit)), and Terrapin-Scanner tests strict key exchange.

### Other MobaXterm protocols range from days of work to years

Implementation cost varies by orders of magnitude. All of the following estimates are author judgement in the notes, not sourced figures:

- **SOCKS and HTTP CONNECT:** days.
- **Telnet with window-size, terminal-type and echo negotiation:** about a week. **Rlogin:** trivial.
- **Serial:** small, but it needs either the separate `System.IO.Ports` package ([SerialPort](https://learn.microsoft.com/en-us/dotnet/api/system.io.ports.serialport)) or raw Win32 calls living in the Windows half.
- **FTP/FTPS and VNC:** medium.
- **Mosh:** large. It needs AES-OCB3 (missing from the BCL), screen-state diffing and a GPL reference implementation to avoid ([mosh.org](https://mosh.org/)).
- **An X server:** a project on its own.
- **Native RDP:** very large. The realistic routes are hosting Windows' `mstscax` control or the native IronRDP .NET bindings ([IronRDP](https://github.com/Devolutions/IronRDP)), both of which bring native dependencies.

## What this means for darkminal and the Remote module

### Table stakes versus differentiators, as one list

| Tier | Feature | Evidence that it belongs here |
|---|---|---|
| Table stakes | SSH2 password, public-key and keyboard-interactive auth; SFTP; session tree with a master-password vault | Universal across both groups ([Termius pricing](https://termius.com/pricing), [MobaXterm](https://mobaxterm.mobatek.net/features.html)) |
| Table stakes | Local, remote and dynamic forwarding; ProxyJump chains; agent forwarding over Pageant and the `\\.\pipe\openssh-ssh-agent` pipe; `~/.ssh/config` and known_hosts | Now free in Termius; standard in Tabby and WindTerm ([Tabby README](https://raw.githubusercontent.com/Eugeny/tabby/master/README.md)) |
| Table stakes | Tabs, splits, logging, Telnet, serial, portable distribution | Every Windows tool reviewed |
| Table stakes | kitty keyboard protocol, mode 2026, OSC 7/8/52/133, bracketed paste, truecolor | Agent CLIs depend on them ([terminal config](https://code.claude.com/docs/en/terminal-config)) |
| Table stakes (2026) | mlkem768x25519 hybrid key exchange and strict key exchange | OpenSSH defaults and warnings ([release notes](https://www.openssh.org/releasenotes.html)) |
| Differentiator | SFTP sidebar tied to the terminal, edit remote files on double-click | MobaXterm-defining; partial elsewhere |
| Differentiator | Persistent remote sessions without tmux (a helper over SSH) | Only Wave, herdr and WezTerm do this; none native on Windows |
| Differentiator | OSC 7501 status sidebar across local and SSH panes, plus hook installers for each agent | Intelligent Terminal is the only Windows consumer |
| Differentiator | SSH certificates, FIDO2 security keys, hybrid post-quantum host keys | Termius, Xshell, Bitvise only |
| Differentiator | Low idle cost and memory from a single NativeAOT executable | Windows Terminal and Electron are weak here ([Austin](https://chadaustin.me/2024/02/windows-terminal-latency/)) |
| Differentiator | A command-line, socket or MCP surface for agents; SFTP drive mount; command-line siblings | XPipe, herdr, Bitvise |
| Defer or delegate | X server, native RDP, VNC, Mosh | Large cost; launch external tools or host `mstscax` instead |

### Architecture follows from the framework's own constraints

The following points are design inference, grounded in the findings above and in the repository's rules:

- **The protocol stack belongs in the portable core.** Transport, key exchange, cipher kernels, authentication, channels, SFTP, forwarding, the agent client, known_hosts, the ssh_config parser and the key-file parsers can all live in `src/Darkraise` with no native imports. That satisfies `CorePortabilityTests` and runs on all three CI operating systems. The OpenSSH agent pipe is reachable through `NamedPipeClientStream`, so it stays in the core too.
- **Windows-only pieces go in `Darkraise.Win32UI`.** These are ConPTY hosting for local shells, Pageant's legacy window-message transport, raw Win32 serial, and Windows Hello or key-storage-provider signing (none of these researched).
- **The data module is the precedent to follow.** It already ships a BCL-only asynchronous PostgreSQL driver, marked `[Experimental]`. It runs a behaviour suite against servers in containers through `tools/data/servers.py`, and it publishes a NativeAOT test app whose counts must match the JIT run. The Remote module can copy that shape directly:
  - an interop matrix against OpenSSH, Dropbear, libssh and AsyncSSH servers in containers;
  - `ssh-audit -c` and Terrapin-Scanner as gates;
  - fuzz targets for the packet, SFTP, agent, known_hosts and key-file parsers, enforced by the repository's existing fuzz-floor gate;
  - SSH.NET's 2026 advisories turned into negative tests.
- **The hand-written cryptography kernels fit the image engine's SIMD discipline.** ChaCha20, Poly1305 and the curve25519 field arithmetic should ship with scalar, 128-bit and 256-bit paths that the NativeAOT check app exercises.

The public API should be async-first and Span-based, like Tmds.Ssh, with credentials passed as `ReadOnlySpan<char>` rather than `string`. It should offer two algorithm profiles: a modern default (post-quantum hybrid and curve25519, AEAD ciphers only, Ed25519, ECDSA and RSA-SHA2 host keys, strict key exchange always on) and an explicit legacy profile for network gear. Host-key handling should keep three cases distinct: trust a new host on first use with an explicit prompt; fail hard on a changed key, showing both fingerprints; and honour `@revoked` and `@cert-authority` entries.

Over SSH, darkminal's biggest strategic choice is the persistence model. Warp, Wave, Zed and VS Code all converged on a small helper on the remote, spoken to over the existing connection. The framework already publishes NativeAOT linux-x64 binaries in CI, so a remote helper written in C# is feasible (inference; its glibc floor is unverified). That helper could own the remote shells, buffer output while disconnected and multiplex agent status, with a plain-terminal fallback when installation is refused. tmux control mode is the compatibility path for users who already live in tmux.

A suggested sequence:

1. **Transport, crypto and auth first:** curve25519, AES-GCM, Ed25519, strict key exchange.
2. **Then sessions, a single exec and ProxyJump.**
3. **Then SFTP with pipelining and `limits@openssh.com`.**
4. **Then forwarding and the agent client.**
5. **Then ML-KEM, certificates and FIDO2.**
6. **Telnet and serial alongside**, because they are cheap.

On the terminal side, OSC 7501, OSC 9/777 and the kitty keyboard protocol should land before any ACP or worktree layer, because they are agent-agnostic and work over SSH with no remote setup.

## Where the evidence is solid, conflicted or missing

Most product facts in this report come from vendor changelogs, the GitHub API and official docs fetched on or around 2026-12-07, and most protocol facts come from IETF drafts, OpenSSH sources and Microsoft Learn. Several points conflict between sources and should not be relied on without rechecking:

| Topic | Conflict |
|---|---|
| MobaXterm current version | Official page says 26.6. Trackers and mirrors cite 26.5 or 26.4 ([versio.io](https://www.versio.io/en/product-release-end-of-life-eol-mobatek-mobaxterm.html)). |
| Devolutions RDM pricing | Vendor frames prices per user per year; Capterra quotes $25–30 per user per month ([Capterra](https://www.capterra.com/p/152245/Remote-Desktop-Manager/pricing/)). |
| Royal TS pricing | Older page shows EUR 49 one-time; licensing blog shows $79 for Desktop Individual ([Royal Apps](https://blog.royalapps.com/blog/licensing-and-versioning)). |
| Termius AI agent | One source mentions a beta "AI Agent"; a competitor says there is no built-in AI. The changelog shows only autocomplete. |
| Warp licensing | Open-sourcing date reported as 28, 29 or 30 April or 7 May. The MIT split for the UI crates appears only in secondary sources. |
| X25519 in .NET 11 | A maintainer hinted at an out-of-band package. The docs claim an OpenSSL backend on macOS, which conflicts with .NET 10 removing macOS OpenSSL support. |
| ML-KEM on Windows | The doc lists "Windows 11 Insiders" only. Availability in retail builds as of December 2026 is unknown. |
| WezTerm SSH backend | Its multiplexing page says libssh2; its `ssh_backend` page says libssh has been the default since 2021. |
| Claude Desktop SSH mode | One doc describes it generally; another says it is beta and off until `sshHostAllowlist` is set. |
| Anthropic Agent SDK billing | Announced 2026-05-13, then paused; later help-centre snapshots disagree. |

Several load-bearing items are **unverified**:

- Which SSH implementations MobaXterm, Bitvise, SecureCRT and Xshell use internally.
- Whether MobaXterm's SFTP sidebar follows the shell's current directory.
- Whether ConPTY passes Sixel, OSC 8, OSC 99 or OSC 7501 through unchanged.
- Whether Windows Terminal supports OSC 133 marks.
- Whether Codex emits OSC 7501.

Several items are **unknown**:

- Any published throughput figures for SSH.NET, Tmds.Ssh or managed ChaCha20 against OpenSSH.
- The minimum algorithms that Dropbear and major network vendors accept.
- How darkminal should store secrets (DPAPI, Credential Manager or Windows Hello), which was not researched.
- Real user sentiment, because no Reddit or Hacker News complaint threads were retrieved for MobaXterm or Bitvise.

Each of these can be settled cheaply. A hands-on check with MobaXterm and Windows Terminal would cover the sidebar and ConPTY questions. The `X25519DiffieHellman` API page's assembly line would settle the .NET 11 question. An interop run against Dropbear and Cisco images would settle the legacy minimum.

## Conclusion

The research changes what "replace MobaXterm" means. In 2026 the defensible moat is not protocol breadth; X servers, RDP and Mosh are each either declining or better delegated. It is the combination nobody ships natively on Windows: Bitvise-grade protocol hygiene with post-quantum key exchange by default, MobaXterm's SFTP-beside-terminal ergonomics, remote sessions that survive disconnects without tmux, and agent status that works the same in local and SSH panes. Because darkminal would own its SSH client in-process, remote output never crosses ConPTY. That turns a Windows weakness that every `ssh.exe`-based terminal inherits into an advantage.

The cost sits almost entirely in the Remote module's foundations, not its features. About six hand-written cryptographic primitives, strict key exchange and relentless bounds-checking are the price of "BCL-only". The framework's existing machinery fits the job: container interop suites, NativeAOT check apps, SIMD kernel guards and the fuzz-floor gate. The two choices that will shape everything after the first release are the persistence model (an AOT-compiled C# helper over SSH versus tmux control mode) and whether the managed ML-KEM fallback ships on day one. Both should be settled in the module's spec before any code is written.
