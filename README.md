# Crashlens

**Why did my PC crash?** Crashlens reads the Windows System log and tells you in plain words.

- Lists every blue screen, sudden reset, forced power-off and hardware (WHEA) error Windows still has on record (up to 6 months), and says how far back that record really goes.
- Reads the crash dumps in `C:\Windows\Minidump` itself — no debugger, no symbols — and names the driver at fault, with how strong the evidence is: the bug check's own fault address, the live part of the crashing stack, or only the instruction pointer. It does not scan stale stack memory, the usual cause of innocent drivers being blamed.
- Checks whether crashes became more frequent after a new driver or Windows update (exact binomial test, corrected for the number of changes tested), and calls it a lead, not proof.
- Explains each stop code (`IRQL_NOT_LESS_OR_EQUAL`, `SYNTHETIC_WATCHDOG_TIMEOUT`, `VIDEO_TDR_FAILURE`, …) and what to try.
- Reads the pattern: different codes every time → unstable RAM/CPU; the same code → one driver; silent resets → power or a hard freeze.
- Optional: starts with Windows and shows a notification after the next crash.
- Runs offline, needs no admin rights, sends nothing anywhere. Its only file is `%AppData%\Crashlens\state.json`. Recent Windows builds lock new dumps to administrators; if you agree to one UAC prompt, Crashlens copies them to `%LocalAppData%\Crashlens\Dumps` and reads them there.

English or Turkish, following the Windows display language.

## Build

Requires the .NET 10 SDK on Windows.

```
dotnet build Crashlens.slnx -c Release
dotnet test
```

## License

MIT
