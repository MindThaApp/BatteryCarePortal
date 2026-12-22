# Check runs: saved-state file states

A check run (see the README) keeps every state file directly in its `--data-root` folder and loads only the simulated
battery, whose charge backend id is `fake`. To see how the Charging page, the tray flyout and the welcome panel handle
a saved state file the app cannot use, put one of the files below into an **empty** data root **before** the launch.
No switch or environment variable is needed. Use a fresh data root for each state.

The two files involved:

- `charge-intent.json`: what the app wants the charge limit to be.
- `charge-originals.json`: the laptop's charge settings from before the app's first change.

| State | Prepare in the data root | Status line (gist) | Primary action |
|---|---|---|---|
| Damaged | `charge-intent.json` containing `{ this is not the app's JSON`, and a valid `charge-originals.json` containing `{ "Version": 1, "Originals": [ { "BackendId": "fake", "CapturedUtc": "2026-12-01T00:00:00+00:00", "Values": { "Limit": "100", "Start": "" } } ] }` | The saved charge settings are damaged | Reset app state |
| Newer | `charge-intent.json` containing `{ "Version": 2, "BackendId": "fake", "Managed": false }` | The saved settings come from a newer version | Update app |
| Lost originals | `charge-intent.json` containing `{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }` and **no** `charge-originals.json` | The laptop's original charge settings are missing or damaged | Reset app state |
| Damaged originals | `charge-originals.json` containing `{ this is not the app's JSON` | Same as lost originals | Reset app state |
| Locked | A valid `charge-intent.json`, for example `{ "Version": 1, "BackendId": "fake", "Managed": false, "LimitOn": false, "Limit": 100 }`, that the current user may not read (see below) | Another program is using the saved settings | Check again |

A damaged `charge-intent.json` without a valid `charge-originals.json` shows the lost-originals state: the app cannot
rule out that its own limit is on.

In every one of these states the limit, value, top-up and restore controls are hidden, and an unapplied limit choice
is dropped with a note; it is never applied.

In the two originals states the one action depends on what the laptop reports. With no limit (the simulated battery
starts that way) it is **Reset app state**. With a limit still on it is **Turn off** instead: on the user's click
only, it sets the limit to 100 % and the status line says the exact factory setting can't be restored. It never
writes while a state file is locked or from a newer version. After it, the page offers **Reset app state**. A check run
therefore shows **Reset app state** in these states; the test `ChargingGuardActionsTests` covers the Turn off state.

**Reset app state** is shown only in the damaged and originals states, where it can work; with usable files it is
never offered.

## Making the locked state

Deny read access to the file for your own account with the script, never with a hand-typed `icacls` command:

    .\scripts\check-run-lock-intent.ps1 -DataRoot "<data-root>"

The script only ever touches `<data-root>\charge-intent.json`, and only when the data root is a check run's own
folder. It stops with exit code 2, without changing anything, when the path is relative, uses `..` or a short `~`
name that can't be expanded, is not an existing folder, is a drive root, is `%LOCALAPPDATA%` or a folder above it, contains `Packages\` or
`\BatteryCarePortal\`, is not inside `%TEMP%` or `C:\ProgramData\StreamPortalTest`, or is a link. Add `-DryRun` to
see the `icacls` command without running it.

The app reads the file as "in use" and shows **Check again**. To end the state while the run is open, remove the rule
and press **Check again**:

    .\scripts\check-run-lock-intent.ps1 -DataRoot "<data-root>" -Undo

Remove the rule before deleting the data root.

## What a reset does in a check run

**Reset app state** never deletes. A damaged file is kept next to it as `<name>.corrupt-<UTC time>` (with ` (2)`,
` (3)` and so on when that name exists), and only the check run's data root is touched. A newer or locked file is
never changed.

The test `CheckRunStateFilesTests` reads these exact files with the simulated backend and checks each state.
