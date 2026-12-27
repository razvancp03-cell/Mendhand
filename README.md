<img src="pictograma.png" alt="Mendhand icon" width="96">

# Mendhand

A free, open-source maintenance app for Windows, with an optional AI assistant that runs on your own PC.

Mendhand checks your PC, explains what it finds in plain language and helps you fix it. It has no ads, accounts or tracking, and it does not clean or change anything until you click.

<img src="captura.png" alt="Mendhand Home page: a score of 82 out of 100, three problems to fix and the programs using the most memory" width="800">

*Example data.*

> **Status: early beta (0.1.0).** So far it has been tested on a single Windows 11 PC. Installing drivers through the app has not been tried yet. Please create a restore point first and report anything that looks wrong.

## What it does

| Page | What you get |
|---|---|
| **Home** | A score out of 100 and a list of problems: disk health and disk errors, low space, unexpected shutdowns and blue screens, antivirus, firewall, UAC and pending restarts |
| **Cleanup** | Removes old temporary files, crash reports and browser caches (Chrome, Edge, Brave, Opera, Firefox). Emptying the Recycle Bin is optional and off by default |
| **Startup** | Turns programs that start with Windows on or off. This can be undone at any time |
| **Programs** | Lists installed programs and opens their own uninstallers |
| **Disk** | Finds files over 100 MB in your folders. It only lists them |
| **Drivers** | Lists installed drivers and checks Windows Update for new ones |
| **Gaming** | Closes the programs you choose and switches to the high performance power plan, then restores your plan when you exit the game |
| **Tools** | Shortcuts to tools included with Windows, such as SFC, DISM, CHKDSK and the memory test |
| **AI assistant** | Answers questions about your PC and suggests what to open next |

The interface is available in English and Romanian.

## What it does not do

- **No registry cleaning and no "RAM boosting".** They do not make a PC faster.
- **No promises of big FPS gains.** Game mode usually helps only a little. In-game graphics settings matter more.
- **No drivers from third-party sites.** Updates come only from Windows Update. For graphics cards, the app links to the manufacturer's website.
- **No temperature readings.**

## How it keeps your files safe

- Cleanup works only in a fixed list of folders and does not follow links to other places.
- Temporary files must be at least 2 days old, and crash reports at least 7 days old.
- The cache of an open browser is skipped. Passwords, cookies and history are not touched.
- Programs are asked to close normally before gaming, never forced.
- Before installing drivers, the app tries to create a restore point. If that fails, it asks whether to continue.

Cleaned files are deleted permanently and do not go to the Recycle Bin. Review the selected categories before you click **Clean selected**.

## Install

You need 64-bit Windows 10 or 11. There is nothing else to install.

1. Download `Mendhand.exe` from the [Releases page](../../releases).
2. Put it in any folder and open it.

The app is not digitally signed, so Windows SmartScreen may show a warning. If you would rather not run a downloaded file, you can [build it yourself](#build-from-source).

Mendhand runs without administrator rights. Some cleanups and tools need them, and Windows asks you first.

**To remove it,** turn off game mode, close the app, then delete `Mendhand.exe` and the folder `%LOCALAPPDATA%\Mendhand`. Startup choices and installed drivers stay as you left them. Ollama and its models are removed separately.

## AI assistant (optional)

Without an AI model, the assistant answers with built-in rules. To add the model:

1. Open **AI assistant** and click **Install Ollama**. [Ollama](https://ollama.com) is a free, separate program that runs AI models on your PC.
2. Click **Check again**, then download the `gemma3:4b` model (about 3.3 GB, once).

Common questions about your PC's health, such as "Why is my PC slow?", are answered by the app itself from the scan. Other questions go to the model, **which can make mistakes**.

The model cannot run anything. It can only suggest buttons from a fixed list, and you decide whether to click them.

Ollama and the Gemma model are not part of Mendhand and have their own terms.

## Privacy

Mendhand sends nothing to its authors. The scan, log and settings stay on your PC, and questions go only to Ollama on the same PC. Ollama models with "cloud" in their name are left out of the list.

The app uses the internet only for actions you start, such as checking for drivers or downloading the AI model. See the full [privacy policy](CONFIDENTIALITATE.md#mendhand-privacy-policy).

## Build from source

You do not need Visual Studio or the .NET SDK. The script uses the C# compiler included with Windows. In PowerShell, from the project folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\compileaza.ps1
```

This creates `Mendhand.exe` in the same folder.

To build and run the main tests:

```powershell
New-Item -ItemType Directory -Force "$env:TEMP\mendhand-tests"
powershell -ExecutionPolicy Bypass -File .\compileaza.ps1 -Teste "$env:TEMP\mendhand-tests"
& "$env:TEMP\mendhand-tests\Teste.exe" "$env:TEMP\mendhand-tests" "$env:TEMP\mendhand-tests\img" logica ro
```

The tests use temporary folders and a simulated power plan, not your real files or settings. The last line should be `TOATE TESTELE AU TRECUT` ("all tests passed").

The compiler supports only C# 5, so newer language features will not build. File names, code comments and test output are mostly in Romanian.

## Report a problem

Open an [issue](../../issues) with your Windows version, what you clicked and what happened. The log at `%LOCALAPPDATA%\Mendhand\jurnal.txt` can help, but read it first and remove anything you do not want to make public.

## License

Copyright (C) 2026 Mendhand contributors

Mendhand is free software under the [GNU General Public License, version 3](LICENSE). It comes with **no warranty**. You can use, change and share it. If you distribute a modified version, you must make its source code available under the same license.
