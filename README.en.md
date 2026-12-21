# <img src="ikony/klient.png" width="48" alt=""> AgentXP

[Polski (full documentation)](README.md)

**An AI agent for old computers: Windows 98, ME, 2000, XP and 7.** You type on the old computer what should be done, and the agent reads,
organises and fixes files there and runs commands. The agent itself (Claude Code) runs on a Windows 11 computer in the same network.

| Where | File | Needs |
|---|---|---|
| Windows 11 | **[⬇ AgentXP-Serwer.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Serwer.exe)** | a Claude account with access to Claude Code, e.g. Pro or Max |
| Old computer | **[⬇ AgentXP-Klient.exe](https://github.com/marekmitonski/AgentXP/releases/latest/download/AgentXP-Klient.exe)** | .NET Framework 2.0 or 3.5 (built into Windows 7) |

The windows are available in English, German, Spanish, French, Portuguese and Polish.

> So far the program has only been tested on Windows 11, not on real old computers. If something does not work on yours, [please report it](https://github.com/marekmitonski/AgentXP/issues).

## Getting started

1. On Windows 11 run `AgentXP-Serwer.exe`. Click **Install / sign in Claude** (if Claude Code is only in the VS Code extension, it offers to add the standalone version), then **Allow in firewall** (once). The server checks the firewall at start and after a network change and shows a message if it blocks connections.
   Tick **Start with Windows** if the server should start by itself after you sign in.
2. On the old computer run `AgentXP-Klient.exe`, choose the server from the list and enter the pairing code shown in the server window.
3. Click **Add...** and choose the folders the agent may see.
4. Tick **Start with Windows** on both computers if they should start by themselves. **Screen view without asking** on the old computer lets you view its screen from Windows 11 at any time (a red bar still shows on the old computer while you do).

It is the same file for every system. What you may have to install first:

| System | Install |
|---|---|
| Windows 7 | nothing |
| Windows XP | .NET Framework 2.0 or 3.5, if missing |
| Windows 2000 | Service Pack 4, Windows Installer 3.0, .NET Framework 2.0 |
| Windows 98 / ME | Internet Explorer 5.01 or newer, Windows Installer 2.0, the original .NET Framework 2.0 (without service packs) |

Windows 95 and NT 4.0 are not supported. The old computer must be in the same network as the Windows 11 one.
On Windows 98 and ME commands run through COMMAND.COM, so only simple commands and programs of that time work.

## Safety

- The agent sees only the folders you add. The old computer enforces this and asks for permission before running commands and deleting files.
- **An approved command can reach outside those folders**, so read it first. **Explain in plain words** gives an AI's opinion, which may be wrong.
- **Undo changes** restores the files from before the agent's last answer. It cannot undo the effects of commands.
- **Screen** on the server shows the old computer's screen (view only). It asks on the old computer every time and shows a red bar there while viewing.
- While the agent works you can keep writing: **Add** (or Enter) passes the message to the agent at its next step; the arrow next to it offers **Send when the work is finished**.
- While the agent works, a line above the text box shows how long it has been working and what it is doing.
- After you allow it, the agent can click, scroll and type on the old computer until the end of its answer. A red bar with **Stop the agent** is shown at the top of the screen meanwhile. Obvious steps (click a field, type, Enter) are done in one go with one screenshot at the end; for screen work Sonnet is faster than Opus.
- When you ask about something on the screen, the agent can take a screenshot after you allow it. Everything visible is then sent to Claude.
- The connection is encrypted with a key made from the pairing code. Do not expose port 47800 to the internet.
- The content of files the agent reads is sent to Claude.
