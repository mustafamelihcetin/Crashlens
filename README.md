# Crashlens

**Why did my PC crash?** Crashlens reads the Windows System log and tells you in plain words.

- Lists every blue screen, sudden reset, forced power-off and hardware (WHEA) error Windows still has on record (up to 6 months), and says how far back that record really goes.
- Reads the crash dumps in `C:\Windows\Minidump` itself — no debugger, no symbols — and names the driver at fault, with how strong the evidence is: the bug check's own fault address, the live part of the crashing stack, or only the instruction pointer. It does not scan stale stack memory, the usual cause of innocent drivers being blamed.
- Leads with one verdict, says how strong the evidence is (strong / moderate / weak), and looks only at the last 30 days for it.
- Decodes hardware (WHEA) errors: which CPU core, which PCIe device, corrected memory errors. Also reads graphics driver resets (TDR), disk errors (bursts counted once), unexpected shutdowns and Windows Memory Diagnostic results.
- Checks whether crashes became more frequent after a new driver or Windows update (exact binomial test, Benjamini–Hochberg adjusted), or from some date with no logged change (scan corrected for the splits tried), and calls it a lead, not proof. Installs are marked on the weekly timeline.
- "I tried this": remembers a fix and later compares the crashes after it with the same time before.
- Saves a plain-text report for forums and repair shops, with the user name, PC name and profile folder removed.
- Shows example data on a PC that has never crashed ("See an example"), clearly marked.
- Explains each stop code (`IRQL_NOT_LESS_OR_EQUAL`, `SYNTHETIC_WATCHDOG_TIMEOUT`, `VIDEO_TDR_FAILURE`, …) and what to try.
- Reads the pattern: different codes every time → unstable RAM/CPU; the same code → one driver; silent resets → power or a hard freeze.
- Optional: starts with Windows and shows a notification after the next crash. While it runs it also watches the log live.
- Runs offline, needs no admin rights, sends nothing anywhere. Its files are `%AppData%\Crashlens\state.json` and its own error log `%LocalAppData%\Crashlens\log.txt`. Recent Windows builds lock new dumps to administrators; in the setup version, if you agree to one UAC prompt, Crashlens copies them to `%LocalAppData%\Crashlens\Dumps` and reads them there.
- The setup version updates itself from GitHub Releases and installs an update only if its SHA-256 matches GitHub's digest. The Microsoft Store version is updated by the Store, uses a startup task instead of the Run key, and never asks for admin rights.

English or Turkish, following the Windows display language.

## Build

Requires the .NET 10 SDK on Windows.

```
dotnet build Crashlens.slnx -c Release
dotnet test
```

Installer: `tools/build-setup.ps1`. Store package: `tools/build-msix.ps1 -IdentityName <Partner Center identity>`. Store screenshots of the example data: `Crashlens.exe --shot file.png --lang en`.

## License

MIT
