# Spreadsheet | C# Object-Oriented Programming

[**Check out the live demo →**](https://spreadsheet.reidreininger.com)

I built this spreadsheet in 2019 for **CPTS 321: Object-Oriented Programming**, using **C#, Windows Forms, and .NET Framework 4.5**. I wrote the original coursework without AI assistance. The 50 × 26 grid supports text, numbers, arithmetic formulas with cell references, cell colors, undo and redo, and saving and loading `.srr_xml` files.

A later browser port adds a minimal Blazor WebAssembly interface that compiles the original C# engine source and runs it entirely in the browser. The [2019 academic snapshot](https://github.com/reininger-school/spreadsheet/commit/2481712ef366f769a446d7dbfaae04fd202e209a) is marked by the `original-work-end` tag, and the original Visual Studio solution remains unchanged.

![Browser spreadsheet showing a project budget with highlighted totals and the formula in the selected cell](docs/images/browser-spreadsheet-budget.png)

## What the project demonstrates

### Formula parsing and object-oriented design

I implemented a parser that uses the shunting-yard algorithm to build an expression tree from infix formulas, handling operator precedence and parentheses. Constants, variables, and binary operators share an abstract `Evaluate()` contract. Each binary operator delegates evaluation to its child nodes, so the same recursive evaluation works across nested expressions. A reflection-based factory discovers operator classes and keeps operator creation separate from parsing. [Explore the expression tree](Spreadsheet_Reid_Reininger/SpreadsheetEngine/ExpressionTree)

### Observer pattern and cell dependencies

Cells publish changes through `INotifyPropertyChanged`. When a referenced cell’s value changes, dependent formulas recalculate, and the engine notifies the Windows Forms interface so it can refresh the affected cells. Editing a formula replaces its old dependency subscriptions, and the engine includes checks for invalid, self, and circular references. [See the spreadsheet model](Spreadsheet_Reid_Reininger/SpreadsheetEngine/Spreadsheet/Spreadsheet.cs)

### Command pattern and undo/redo

Text edits and background color changes are command objects that capture the previous cell state. A command manager uses separate undo and redo stacks to reverse or replay changes. Coloring a selection is one command, so a single undo restores each selected cell’s previous color. [See the command manager](Spreadsheet_Reid_Reininger/SpreadsheetEngine/Spreadsheet/CommandManager.cs)

### MVC-style separation and project boundaries

The engine assembly owns cell state, formula evaluation, edit history, and XML persistence. The Windows Forms project handles rendering and user input, with form event handlers serving as the controller. A separate console application references the same engine assembly to evaluate expressions independently of the spreadsheet grid. [Windows Forms interface](Spreadsheet_Reid_Reininger/Spreadsheet_Reid_Reininger/Form1.cs) · [Expression tree console app](Spreadsheet_Reid_Reininger/ExpressionTreeApp/Program.cs)

### Automated unit testing

The separate NUnit 3 test project uses parameterized cases for expression evaluation and invalid references, along with focused tests for change notifications, dependency handling, command execution and reversal, and XML persistence. The solution also includes a separate threading exercise that uses background workers and marshals updates back to the Windows Forms UI thread, with its own NUnit project. [Spreadsheet tests](Spreadsheet_Reid_Reininger/CellTests) · [Threading exercise](Spreadsheet_Reid_Reininger/Asynchronous) · [Threading tests](Spreadsheet_Reid_Reininger/TestAsynchronous)

## Run the browser demo

With the **.NET 10 SDK** installed, run this from the repository root and open `http://localhost:5187`.

```sh
dotnet run --project browser-app/SpreadsheetBrowser.csproj
```

Try entering `6` in **A1**, `4` in **B1**, and `=A1+B1*2` in **C1**. C1 evaluates to `14`. Change B1 to `5` and C1 recalculates to `16`. Click **Undo** to return it to `14`.

The browser demo saves the sheet in local storage and can import and export the original XML format. The published app can be served by a static host. [Browser build and deployment instructions](browser-app/README.md)

For the desktop version and original NUnit projects, open the [original solution](Spreadsheet_Reid_Reininger/Spreadsheet_Reid_Reininger.sln) in Visual Studio 2019 on Windows with the .NET Framework 4.5 targeting tools available.
