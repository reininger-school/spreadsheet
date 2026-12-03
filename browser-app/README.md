# Spreadsheet browser app

This is a separate browser implementation of the original 50 by 26 spreadsheet. The legacy Windows Forms solution remains unchanged.

## Run locally

1. Install Node.js 20 or later and .NET 10 SDK.
2. In one terminal, from this folder, run `dotnet run --project engine-api/SpreadsheetApi.csproj`.
3. In a second terminal, from this folder, run `npm install` and `npm run dev`.
4. Open the local URL Vite prints.

`npm run build` creates a static production build in `dist/`.

The browser UI calls the C# engine through the local API. The API compiles the original engine source files directly, without modifying the legacy Windows Forms solution. Each browser profile gets a random session ID stored in local storage; the API keeps one independent C# spreadsheet per ID. Opening the app in a separate browser profile creates a separate sheet. Sheet changes are written to disk and restored when the API starts; read-only requests update the session's activity time without rewriting the sheet. By default, files are stored in `~/Library/Application Support/SpreadsheetBrowser/sessions` on macOS. Set `SPREADSHEET_DATA_DIR` to choose another location.

Sessions expire after 30 days without activity; an hourly cleanup removes expired files. Set `SPREADSHEET_SESSION_IDLE_DAYS` to a positive number to change this timeout. Undo and redo history is held in memory and resets when the API restarts. Session IDs are not authenticated accounts; anyone who obtains an ID can access that session. The app supports cell values, arithmetic formulas and cell references, per-cell background colors, undo/redo, and import/export of the legacy `.srr_xml` format. Select a cell and edit its content in the formula bar; the edit is committed when you leave the field.

Resource defaults are 100 active in-memory sessions, 30 minutes of in-memory idle time, and 256 MiB of persisted session files. Inactive sessions are evicted from memory but their files remain until the 30-day expiration. Set `SPREADSHEET_MAX_ACTIVE_SESSIONS`, `SPREADSHEET_MEMORY_IDLE_MINUTES`, and `SPREADSHEET_MAX_STORAGE_MB` to adjust these limits. Requests are rejected with 429 when the active-session cap is reached and 507 when the storage quota is reached.

API traffic is limited to a burst of 120 requests per client, replenishing at 60 requests per minute, and 1,000 total requests per minute across the instance. At most 64 API requests and 2 XML imports run concurrently. Rate-limited requests receive 429 responses.

XML import rejects DTD declarations and external entities, and is limited to 10 MiB per upload. Other API requests are limited to 64 KiB; cell text and formulas are limited to 4,096 characters.
