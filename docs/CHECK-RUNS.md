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

The simulated battery starts with no limit, so in the two originals states **Reset app state** is enabled. With a
real laptop that still reports a limit it stays disabled, and its tooltip says to turn the limit off first.

## Making the locked state

Deny read access to the file for your own account, inside the check run's data root only:

    icacls "<data-root>\charge-intent.json" /deny "%USERNAME%:(RD)"

The app reads the file as "in use" and shows **Check again**. To end the state while the run is open, remove the rule
and press **Check again**:

    icacls "<data-root>\charge-intent.json" /remove:d "%USERNAME%"

Remove the rule before deleting the data root.

## What a reset does in a check run

**Reset app state** never deletes. A damaged file is kept next to it as `<name>.corrupt-<UTC time>` (with ` (2)`,
` (3)` and so on when that name exists), and only the check run's data root is touched. A newer or locked file is
never changed.

The test `CheckRunStateFilesTests` reads these exact files with the simulated backend and checks each state.
