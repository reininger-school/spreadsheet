# Spreadsheet browser app

This is a separate browser implementation of the original 50 by 26 spreadsheet. The legacy Windows Forms solution remains unchanged.

## Run locally

1. Install Node.js 20 or later and .NET 10 SDK.
2. In one terminal, from this folder, run `dotnet run --project engine-api/SpreadsheetApi.csproj`.
3. In a second terminal, from this folder, run `npm install` and `npm run dev`.
4. Open the local URL Vite prints.

`npm run build` creates a static production build in `dist/`.

The browser UI calls the C# engine through the local API. The API compiles the original engine source files directly, without modifying the legacy Windows Forms solution. The app supports cell values, arithmetic formulas and cell references, per-cell background colors, undo/redo, and import/export of the legacy `.srr_xml` format. Select a cell, edit its content in the formula bar, and press Enter to commit.
