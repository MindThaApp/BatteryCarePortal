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
| Lost originals | `charge-intent.json` containing `{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }` and **no** `charge-originals.json` | The laptop's original charge settings are missing or damaged | Reset app state (Turn off with the limit on, see below) |
| Damaged originals | `charge-originals.json` containing `{ this is not the app's JSON` | Same as lost originals | Reset app state |
| Locked | A valid `charge-intent.json`, for example `{ "Version": 1, "BackendId": "fake", "Managed": false, "LimitOn": false, "Limit": 100 }`, that the current user may not read (see below) | Another program is using the saved settings | Check again |

A damaged `charge-intent.json` without a valid `charge-originals.json` shows the lost-originals state: the app cannot
rule out that its own limit is on.

In every one of these states the limit, value, top-up and restore controls are hidden, and an unapplied limit choice
is dropped with a note; it is never applied.

In the two originals states the one action depends on what the laptop reports. With no limit (the simulated battery
starts that way) it is **Reset app state**. With a limit still on it is **Turn off** instead: on the user's click
only, it sets the limit to 100 % and the status line says the exact factory setting can't be restored. It never
writes while a state file is locked or from a newer version. After it, the page offers **Reset app state** when the
originals file is damaged; with a missing file the page is simply ready. When Power Plan Manager manages charging, the
page offers **Open Power Plan Manager** instead of Turn off, because the app may not change the limit then. When the
limit can't be read, it offers **Check again**. Use the start file below to reach these states in a check run.

With a newer `charge-intent.json` and a usable `charge-originals.json`, the page also shows **Restore laptop
defaults**: the restore does not need the intent file.

## Starting values of the simulated battery

A check run reads `check-run-start.json` from its data root, once, at start. It sets only the simulated battery: the
starting charge limit, whether the limit can be read, whether this version can change it at all (`CannotChange`), and
whether Power Plan Manager manages charging. A normal start
never reads this file, and the app never writes it. Anything it does not know (a missing or unreadable file, broken
JSON, an unknown field, a `Version` other than 1, a limit outside 50 to 100) gives the defaults: limit 100 %, readable,
no Power Plan Manager. Every field but `Version` is optional.

| State | Prepare in an empty data root | Primary action |
|---|---|---|
| Limit on at 80 %, originals saved | `check-run-start.json` containing `{ "Version": 1, "Limit": 80 }`, `charge-intent.json` containing `{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }` and `charge-originals.json` containing `{ "Version": 1, "Originals": [ { "BackendId": "fake", "CapturedUtc": "2026-12-01T00:00:00+00:00", "Values": { "Limit": "100", "Start": "" } } ] }` | None: the page is ready, limit on |
| Limit on at 80 %, originals lost | `check-run-start.json` containing `{ "Version": 1, "Limit": 80 }`, `charge-intent.json` containing `{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }` and **no** `charge-originals.json` | Turn off |
| Limit can't be read | `check-run-start.json` containing `{ "Version": 1, "LimitReadable": false }`. Add the lost-originals intent above to see **Check again** on the Charging page | Try again, which only reads (Check again with lost originals). No switch, nothing is written |
| This version can't change the limit | `check-run-start.json` containing `{ "Version": 1, "CannotChange": "dell-helper-only" }`. Also `hp-helper-only` and `asus-not-reported` (its own cause) | How to set it: the steps for the maker's own app, on every surface |
| The laptop's driver refused while the app ran | `check-run-start.json` containing `{ "Version": 1, "CannotChange": "lenovo-helper-only" }`, or `lenovo-read-refused` for refused reads. With an unfinished top-up in `charge-intent.json` and the limit off, the first one shows the unfinished top-up | How to set it, and Check again: a device check that never changes the limit |
| Power Plan Manager manages charging | `check-run-start.json` containing `{ "Version": 1, "Limit": 80, "PowerPlanManagerManagesCharging": true }`. Add the lost-originals intent above to see Open Power Plan Manager in place of Turn off | Open Power Plan Manager |

The test `CheckRunLaunchHardeningTests` reads these exact start files.

**Reset app state** is shown only in the damaged and originals states, where it can work; with usable files it is
never offered.

## Laptops this version can't change

On some laptops only the administrator helper could change the limit, and the helper of this version can't. The app then
offers no switch and asks for no approval. The Charging page, tray flyout, tray menu, welcome and Overview name the cause
and offer **How to set it**, which shows text only. `WriteGateContext.HelperCanChangeLimits` turns the helper path on once
the helper works; the app never sets it today. A Lenovo laptop keeps its direct way and gets this state only after its
driver refused a write. One refused read is "can't be read", and nothing is written then either; three in a row, at least
five seconds apart, count as refused and lead to the same steps. **Check again** then runs a new device check, which only
reads, and the steps stay until a read works.

## When the start can't put the limit back

After a top-up that did not end (quit, crash, or a refused write) the start of the app puts the limit back once, after the
first device check that finds a way to change it. Without one, or while the saved file is in use or another change runs,
the check is tried again after 10 s, 30 s, 2 min and 5 min. When that ends without the limit, one notification per top-up
and run names the cause, and the Charging page keeps the action that helps (**Check again**, **How to set it** or **Open
Settings**). **Check again** only reads; the start's own re-apply, if it has not run yet, runs once after it. From then on
**Check again** never leads to a write.

## Opening the tray flyout

A check run has no tray icon. Add `--open-tray-flyout` to `--check-run --data-root=<folder>` and the flyout opens by
itself about three seconds after the start, off-screen and without taking the focus. The check-run log then has a line
with its size and one with its state (`tray flyout state: ...`). The switch works only with `--check-run`, its own data
root and the simulated battery; a normal start and a link ignore it.

With the start file `{ "Version": 1, "LimitReadable": false }` and no other state file the flyout shows the state
"Not known": the cause, no limit switch, and **Try again**, which only reads the laptop again. In an empty data root it
shows that no limit was chosen yet, with **Choose a limit** instead of the switch.

## A limit that is not known to have been set

The app puts a limit back by itself only when it knows that the laptop took it: `charge-intent.json` then holds
`WrittenLimit` with the same value as `Limit`, and `MarkedUtc` with the same time as `UpdatedUtc`. A file without them
(an older version saved it, or the app ended before the laptop confirmed the limit) is only compared with the laptop. When
the laptop reports that limit, the app adds the two fields. Otherwise it writes nothing, and the Charging page says that
it is not known whether the limit was set and offers **Turn on again**. To see it, put
`{ "Version": 1, "BackendId": "fake", "Managed": true, "LimitOn": true, "Limit": 80 }` and the valid
`charge-originals.json` from the first table into an empty data root.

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
