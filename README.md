# ChatGPT Limit Ring

See how much of your primary Codex quota is left at a glance. A thin white arc wraps around the existing ChatGPT icon on the Windows 11 taskbar.

| On the taskbar (44 × 48 pixels) | Same screenshot, enlarged 4× |
|:---:|:---:|
| <img src="docs/ChatGPT-ring.png" width="44" height="48" alt="ChatGPT taskbar icon with a white arc showing the remaining quota"> | <img src="docs/ChatGPT-ring.png" width="176" height="192" alt="Enlarged view of the same icon and quota ring"> |

The white arc starts at 12 o’clock and runs clockwise. It gets shorter as you use your quota. The faint part of the ring shows how much you’ve used.

The ring follows the icon on each monitor. Clicks, right-clicks, and hover actions still reach the taskbar button. The ring hides when the button is covered or usage data is unavailable.

## Build and run

You’ll need Windows 11 x64, .NET Framework 4.8 or a later 4.x release, and the ChatGPT desktop app from the `OpenAI.Codex` package. Sign in to ChatGPT before running the utility.

Download the source, extract it to a folder you can write to, and run `Build.cmd`. The script uses the compiler included with .NET Framework.

| What you want to do | What to run |
|---|---|
| Start the ring once | Open ChatGPT, then run `ChatGPTLimitRing.exe`. |
| Start the ring automatically with ChatGPT | Run `Enable.exe`. It creates a task for the current user in Windows Task Scheduler. |
| Stop the ring until the next ChatGPT launch | Run `Stop.exe`. |
| Restart the ring | Run `Restart.exe` while ChatGPT is running. |
| Turn off automatic startup and stop the ring | Run `Disable.exe`. It removes the scheduled task. Do this before moving or deleting the folder. |

The ring closes when you fully quit ChatGPT. Minimizing ChatGPT to the system tray keeps the app and the ring running.

## How it works

The utility reads the primary Codex rate limit window (`codex.primary`) from the bundled app server. It listens for updates and checks again every 45 seconds. It sends no requests to a model.

Automatic startup relies on event 201 in the `Microsoft-Windows-AppModel-Runtime/Admin` log. To position the ring, Windows UI Automation must expose the ChatGPT taskbar button.

## Tests and diagnostics

Run `Test.cmd` to check quota calculations and rendering with simulated data.

While the ring is running, you can also use two PowerShell scripts in `src/checks`.

- `HitTest.ps1` checks whether mouse input passes through the ring without sending any clicks.
- `Measure.ps1` measures CPU and memory use for the ring and its child processes.

Both scripts call `--status`, which writes the current quota reading and diagnostic details to a local `status.json` file. Git ignores this file.
