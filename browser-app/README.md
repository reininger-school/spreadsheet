# Spreadsheet browser app

This is a static Blazor WebAssembly app. It runs the original C# spreadsheet engine in the browser and does not need the API server or Node.js. The legacy Windows Forms project remains unchanged.

## Run locally

Install the .NET 10 SDK, then run from the repository root:

```sh
dotnet run --project browser-app/SpreadsheetBrowser.csproj
```

Open the localhost URL printed by `dotnet run`.

## Publish for static hosting

```sh
dotnet publish browser-app/SpreadsheetBrowser.csproj -c Release -o publish
```

Deploy the contents of `publish/wwwroot` to a static file host. The WebAssembly workload can reduce the published download size; install it with `dotnet workload install wasm-tools` if desired.

Spreadsheet data is saved in the current browser profile's local storage. Each browser profile has its own independent sheet; there is no server-side storage, account system, or synchronization. Use Open and Save to move sheets as `.srr_xml` files.

The app supports cell values, arithmetic formulas and cell references, background colors, undo/redo, keyboard navigation, and import/export of the legacy XML format. It includes the disclaimer in [DISCLAIMER.md](DISCLAIMER.md).
