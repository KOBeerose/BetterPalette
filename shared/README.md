# shared/: data both apps read

| File | What |
|---|---|
| `settings-pages.json` | The Settings sidebar: pages, titles, subtitles, icon tiles and order. Seeded from the Mac's `SettingsPage`; the Windows app embeds it (`SettingsPages.cs`) |
| `bangs.json` | Kagi's bang list (MIT), used by the bang search on both platforms (`THIRD_PARTY.md`) |

Keep the shape of these files stable: both shells read them. A change here needs a matching change on both sides (see [.agent/conventions.md](../.agent/conventions.md#platform-parity)).
