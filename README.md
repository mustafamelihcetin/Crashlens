# Crashlens

**Why did my PC crash?** Crashlens reads the Windows System log and tells you in plain words.

- Lists every blue screen, sudden reset, forced power-off and hardware (WHEA) error from the last 6 months.
- Explains each stop code (`IRQL_NOT_LESS_OR_EQUAL`, `SYNTHETIC_WATCHDOG_TIMEOUT`, `VIDEO_TDR_FAILURE`, …) and what to try.
- Reads the pattern: different codes every time → unstable RAM/CPU; the same code → one driver; silent resets → power or a hard freeze.
- Optional: starts with Windows and shows a notification after the next crash.
- Runs offline, needs no admin rights, sends nothing anywhere. Its only file is `%AppData%\Crashlens\state.json`.

English or Turkish, following the Windows display language.

## Build

Requires the .NET 10 SDK on Windows.

```
dotnet build Crashlens.slnx -c Release
dotnet test
```

## License

MIT
