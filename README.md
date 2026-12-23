# CozyBot

Laggieo's stream bot: one C# library that runs inside [Streamer.bot](https://streamer.bot) 1.0.7, with a panel in OBS.

| Folder | Contents |
|---|---|
| `src\CozyBot` | The bot (.NET Framework 4.8.1). `Core` is shared, every other folder is one module |
| `src\Loader` | The one C# step inside Streamer.bot. It loads the bot and swaps versions |
| `src\Helper` | Pop-ups, the `!sos` sound and the restart tool |
| `src\Panel`, `src\Overlay` | The OBS dock and the alert overlay, plain HTML and JavaScript |
| `src\Defaults` | Messages and banned phrases the bot ships with |
| `src\Tests` | One test per module |
| `tools` | Build, gift folder and release scripts |
| `docs` | Setup guide and command sheet |
| `Streamer.bot` | A clean copy of the app, not in git |

## Build

```powershell
dotnet test src\Tests
pwsh tools\build.ps1 -Version 1.0.0
pwsh tools\make-gift.ps1 -Version 1.0.0
```

`make-gift.ps1` writes `dist\LaggieoBot`, the folder that goes on her PC.

## Release an update

1. Once only: `pwsh tools\new-key.ps1` makes the signing key. Keep an offline copy of it. Put `owner/name` of the public repository in `src\Defaults\update.json`.
2. `pwsh tools\release.ps1 -Version 1.1.0 -Notes "What is new"` builds and signs it. Adding `-Publish` puts it on GitHub.
3. Her panel offers the update, and installs it when she accepts and isn't live.

The version she gets first must already contain the public key and repository name, or it will never look for updates.

## Rules

- No text-to-speech, and no sound except for `!sos`.
- Never start a stream while testing.
- Never share or commit `data\` or `Streamer.bot\data\`: they hold sign-ins and viewer records.
