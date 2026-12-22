# Store submission set: Battery Care Portal 0.4.0

Package: builds\0.4.0\BatteryCarePortal_0.4.0.0.msixupload (x64 + ARM64 bundle, unsigned; the Store signs it). The builds folder is not committed.

## Identity (must match Partner Center exactly)

- Package identity name: 34458MindtheApp.BatteryCarePortal (confirm against Product identity in Partner Center before upload)
- Publisher: CN=FE63C3BB-418B-484C-852F-E7985F260BC3 (the account publisher, the same as the other Portal apps)
- Publisher display name: MindtheApp
- Version 0.4.0.0 (revision 0, as the Store requires)

## Listing languages

- en-US: docs/store-listing.md (description, short description, features, search terms, what's new).
- en-GB: use the same text. It already uses British spelling where it matters (colour), so no separate copy is needed.
- The app UI is English only (Strings\en-US), so the listing is English only for this first submission. Translations of the listing should follow the app's own localisation.

## Pricing and availability

Free, no add-ons, all features included (owner decision 2026-11-16, recorded in project notes). All markets, no trial, visibility public.

## Age rating (IARC questionnaire answers)

- Category: Utilities, productivity or reference.
- Violence, blood, fear, sexual content, language, crude humour, drugs, alcohol, tobacco, gambling: none.
- User-generated content, chat, user interaction, sharing of location: none.
- Personal information collected or shared: none (anonymous crash reports only, off with one switch; no account).
- Purchases, ads, web browsing: none.
- Expected result: 3+ / PEGI 3 / ESRB Everyone.

## Privacy and support

- Privacy policy URL: https://github.com/MindThaApp/BatteryCarePortal/blob/main/docs/privacy-policy.md
- Support contact: mindthaapp@gmail.com
- Copyright: (c) 2026 MindThaApp

## Capabilities declared

- runFullTrust (restricted capability). No other capabilities.
- The manifest also declares a startup task (off by default, the user turns it on), a battery-care-portal: protocol, toast activation and a COM server for notifications.

## Notes for certification

Battery Care Portal is a packaged desktop (full trust) WinUI app that sets the battery charge limit on laptops.

Why runFullTrust: the charge limit is a firmware setting. The app reads and writes it through WMI and, on Lenovo laptops with conservation mode (verified on IdeaPad and Yoga; other Lenovo models with the driver under the beta opt-in), through the Lenovo energy-management device (\\.\EnergyDrv) with DeviceIoControl. These calls are not available to a sandboxed app.

Behaviour to know when testing:
- On a PC without a battery (or a laptop that is not supported) the app starts in monitor mode and writes nothing. On a laptop whose model has not been verified (Dell, HP, and Lenovo laptops other than IdeaPad and Yoga that have the Lenovo energy-management driver for conservation mode), the app writes nothing unless the user turns on beta testing in Settings.
- Every change is read back to confirm it worked. The original firmware values are saved first and can be put back from the Charging page (Restore defaults).
- Some makes need administrator approval to change the limit. The app then shows a standard Windows UAC prompt for a short-lived Windows PowerShell helper. The helper runs from a ProgramData folder that only SYSTEM and Administrators can write, takes its plan as data, and reports back over the app's own named pipe. Nothing is installed.
- The charge limit is a persistent firmware setting. If the app closes or crashes during a temporary top-up, it tries to restore the user's steady-state limit on exit or at the next start without prompting for elevation or overriding a limit set elsewhere (if unattended recovery cannot run, the Charging page prompts the user). If the app is uninstalled, the limit the user chose stays in the firmware; the user can put the original values back first with Restore defaults.
- No account is needed. Crash reports are anonymous, on by default, can be turned off in the first-run welcome or Settings > Privacy, and are described in the privacy policy.
- To exercise the app without a laptop: the app opens in monitor mode on a desktop PC; there are no sign-in steps.

## What's new (0.4.0)

See docs/store-listing.md, section "What's new in this version".

## Still to do before submitting (owner)

- Upload at least one screenshot; the plan for eight is in docs/store-listing.md. None are captured yet.
- Confirm the package identity name above in Partner Center.
- Upload builds\0.4.0\BatteryCarePortal_0.4.0.0.msixupload and submit.
