# Lenovo test checklist

For a Lenovo IdeaPad or Yoga. Install steps are in Install.txt next to the package.

## Before you start
1. If Power Plan Manager is installed, turn its battery care off (or uninstall it).
2. Open Lenovo Vantage and write down the current conservation mode (on or off).

## Checks
1. Install the package and open Battery Care Portal.
2. On Overview, check "Device support" says Supported.
3. Press "Copy diagnostics report". Paste it somewhere (Notepad) and check it has text.
4. Turn the charge limit on. You should get at most one administrator prompt, and only if the driver needs it. Confirm in Lenovo Vantage that conservation mode is now on.
5. Turn the limit off. Confirm in Vantage that it is off.
6. Press "Restore laptop defaults". Vantage should show what you wrote down at the start.
7. Turn the limit on again, then quit the app completely. Check in Vantage that it is still on.
8. With the limit on, put the laptop to sleep, wake it, and check Vantage again.
9. Right after a restart (cold reads), turn the limit on from the tray icon's menu. If the app says the laptop "was not ready within 10 seconds of your click", note it: a click is good for 10 seconds from the click to the start of the write, and that time includes the app's first reads of the laptop.

## For the developer on the hardware session
- A click is dropped when its write cannot start within `ChargeWriteLock.ClickValidFor` (10 s) of the click. Run a debug build with a debugger or DebugView attached: each limit write logs `limit write starts N ms after the newest click`. Record the slowest cold value; if it comes near 10 s, raise the limit before release.
- Check runs log the same time on their `simulated limit write N started` line.

## What to send back
- The diagnostics report (from step 3, or a fresh one after any problem).
- Any error text or message you saw, and which step it happened at.
- What Vantage showed at the start and at the end.
