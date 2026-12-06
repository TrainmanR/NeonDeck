# Neon Deck

A compact Windows taskbar player for Spotify, with permanently visible playback controls, album art, track information, and upcoming songs.

Neon Deck runs as an independent overlay in available taskbar space. When the taskbar is crowded, it moves just above it. It does not inject code into Explorer or modify Spotify.

## Features

- Previous, play/pause, next, seeking, album art, and elapsed/total time through Windows media controls.
- Windows taskbar light/dark and accent-color syncing, with a transparent player surface.
- Setup and queue dialogs that follow the Windows app theme, with native controls and supported caption/corner styling.
- An optional neon theme and retrowave animation from the right-click menu.
- An Up next line and a popup showing the next five songs through Spotify's read-only queue API.
- Optional startup shortcut, repositioning, reconnect, and disconnect controls.

The five additional radio-light concepts are design demos and are not implemented here. The dialogs use Windows Forms; WinUI/Mica backdrops are not implemented.

## Build and run

Use Windows x64 with .NET Framework 4.8 and Windows media-control APIs available. No .NET SDK or third-party NuGet packages are required. The build uses the compiler and Windows runtime metadata installed with Windows.

From PowerShell in this directory:

```powershell
.\build.ps1
.\NeonDeck.exe
```

Keep `NeonDeck.exe.config` beside `NeonDeck.exe` when moving the application. Start Spotify and play a song, then use Neon Deck's right-click menu for appearance, queue setup, and startup options.

The executable is unsigned. Windows Application Control may block it. `sign.ps1` supports an existing trusted code-signing certificate; it does not create a certificate or change Windows security settings.

## Connect upcoming songs

Playback controls work through Windows without a Spotify Web API connection. Upcoming songs require Spotify Premium and your own Spotify Developer app Client ID. A client secret is never needed.

1. Right-click Neon Deck and choose **Connect Spotify queue**.
2. Open the [Spotify Developer Dashboard](https://developer.spotify.com/dashboard) and create a Web API app, or use your existing app.
3. Add this exact redirect URI in the app settings:

   ```text
   http://127.0.0.1:58749/callback
   ```

4. Paste the app's public Client ID into Neon Deck and click **Connect Spotify**.
5. Complete Spotify authorization in the browser, then return to Neon Deck.

The connection uses Authorization Code with PKCE and the read-only scopes `user-read-currently-playing` and `user-read-playback-state`. Queue requests refresh about every 30 seconds and shortly after track changes. Spotify's rate-limit delays take priority. Cached results are marked stale, and a mismatch with the local track is identified.

If the browser says authorization was received but the app fails afterward, start a fresh connection attempt. Do not reload an old callback URL. **Copy diagnostic** provides a sanitized stage/error report without authorization codes, OAuth state, PKCE verifiers, tokens, or the Client ID.

## Local data

Neon Deck stores connection data under `%LocalAppData%\NeonDeck`:

- Refresh tokens are protected with Windows DPAPI for the current user.
- Access tokens remain in memory.
- The public Client ID is remembered for future setup attempts.
- Connection diagnostics contain only safe stage/runtime/TLS information.

**Disconnect Spotify queue** removes the saved connection. Spotify's account Apps page can revoke server-side authorization. Never commit local connection files or signing credentials; they are excluded by `.gitignore`.

## Tests and current status

```powershell
.\test.ps1
```

The offline checks cover layout placement, PKCE challenge/state validation, sanitized OAuth errors, queue parsing, encrypted token storage, refresh retries, and rate limiting. Queue tests use fake HTTP responses and do not contact Spotify.

Version 0.4 and its queue tests compile. Runtime execution was blocked by Windows Application Control in the development environment, so the updated connection flow, transparent composition, native appearance, and live theme changes still need desktop verification. The older placement checks passed in version 0.2. The modern TLS defaults address a suspected post-callback networking issue; that diagnosis is not confirmed.

## Source map

| File | Purpose |
| --- | --- |
| `NeonDeck.cs` | Main player, media controls, placement, and menus |
| `Layout.cs` | Free-space selection on the taskbar |
| `SpotifyQueue.cs` | PKCE connection, queue API, token storage, and diagnostics |
| `QueueWindows.cs` | Setup and upcoming-song dialogs |
| `WindowsAppearance.cs` | Windows theme and accent syncing |
| `WindowLayer.cs` | Per-pixel transparent window composition |
| `LayoutTests.cs`, `QueueTests.cs` | Offline checks |
| `build.ps1`, `test.ps1`, `sign.ps1` | Build, verification, and optional signing |

No license has been selected. This project is not affiliated with Spotify or Microsoft.
