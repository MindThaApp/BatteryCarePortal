# Battery Care Portal

Charge limit and battery health for Windows laptops.

See the [User guide](docs/USER-GUIDE.md) for everyday use and [Privacy policy](docs/privacy-policy.md) for data handling.

## Check runs

A check run starts the app with the simulated battery only, in its own data folder, with every window off-screen and
never activated. It works from the unpackaged build output:

    BatteryCarePortal.App.exe --check-run --offscreen --exit-after=30 --data-root=<full path to an empty folder>

- `--data-root` (or the `BCP_DATA_ROOT` environment variable) is required. Every settings, history, intent and log
  file goes under it. A folder at or inside `%LOCALAPPDATA%\Packages`, `%LOCALAPPDATA%\BatteryCarePortal`, the
  package's LocalFolder, or `%LOCALAPPDATA%` itself is refused. The folder must be on a drive letter (`D:\checks\run1`,
  with or without a `\\?\` prefix): network (UNC), `\\?\GLOBALROOT\` and `\\?\Volume{...}\` paths are refused, and so is
  a path through a folder link that cannot be followed to a drive-letter folder (a volume mount, a loop).
- Any check-run switch without a usable data root exits with code 2 before anything starts. A check run that would
  create a real hardware provider (WMI, battery driver, vendor backend, elevated helper, energy meter, Store) exits with
  code 3.
- `<data-root>\logs\check-run.log` lists the battery providers that were loaded.
- The run ends after `--exit-after` seconds through the normal quit path (exit code 0), or by stopping its process ID.
- A normal start (no switches, packaged) is unchanged.
- To show a locked, damaged, newer or lost-originals state file, place the file before the launch as described in
  [docs/CHECK-RUNS.md](docs/CHECK-RUNS.md).
