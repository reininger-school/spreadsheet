using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cpts321;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace SpreadsheetBrowser;

public partial class SheetApp
{
    private const int MaxCellTextLength = 4096;
    private const long MaxImportBytes = 10 * 1024 * 1024;
    private static readonly CellAddress FirstCell = new(0, 0);

    private readonly Spreadsheet _sheet = new(50, 26);
    private CellAddress _activeAddress = FirstCell;
    private CellRange _selection = CellRange.Between(FirstCell, FirstCell);
    private CellAddress? _dragOrigin;
    private bool _dragExtendedSelection;
    private CellAddress? _editingAddress;
    private string _formulaText = string.Empty;
    private bool _focusCellAfterRender;
    private ElementReference _grid;
    private DotNetObjectReference<SheetApp>? _selfReference;

    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ILogger<SheetApp> Logger { get; set; } = default!;

    private Cell ActiveCell => GetCell(_activeAddress);
    private string ActiveCellName => $"{ColumnName(_activeAddress.Column)}{_activeAddress.Row + 1}";
    private string ActiveCellText => ActiveCell.Text ?? string.Empty;
    private string ActiveCellColor => ColorHex(ActiveCell.BGColor);

    protected override async Task OnInitializedAsync()
    {
        try
        {
            var xml = await JS.InvokeAsync<string?>("spreadsheet.loadLocal");
            if (string.IsNullOrEmpty(xml))
            {
                BudgetExample.Populate(_sheet);
                ActivateCell(new CellAddress(Row: 9, Column: 3)); // D10 shows the total formula.
                _focusCellAfterRender = true;
                await SaveToBrowserAsync();
            }
            else
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
                SpreadsheetXmlImport.LoadInto(_sheet, stream);
            }
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not restore this browser's saved sheet.");
        }

        _formulaText = ActiveCellText;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender || _focusCellAfterRender)
        {
            _focusCellAfterRender = false;
            await FocusActiveCellAsync();
        }

        if (firstRender)
        {
            _selfReference = DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("spreadsheet.enableTouchSelection", _grid, _selfReference);
        }
    }

    [JSInvokable]
    public async Task SelectRangeFromTouch(int startRow, int startColumn, int endRow, int endColumn)
    {
        var origin = new CellAddress(startRow, startColumn);
        var end = new CellAddress(endRow, endColumn);
        // Update the selection while the previous edit is saved.
        var pendingSave = CommitEditAsync();
        ActivateCell(origin, CellRange.Between(origin, end));
        await InvokeAsync(StateHasChanged);
        await pendingSave;
    }

    private Cell GetCell(CellAddress address) => _sheet.GetCell(address.Row, address.Column)!;

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (var value = index + 1; value > 0; value = (value - 1) / 26)
        {
            name = (char)('A' + (value - 1) % 26) + name;
        }

        return name;
    }

    private static string ColorHex(uint color) => $"#{color & 0xffffff:x6}";

    private string CellDisplayValue(CellAddress address, Cell cell) =>
        _editingAddress == address ? _formulaText : cell.Value ?? string.Empty;

    private string SelectionClasses(CellAddress address)
    {
        if (!_selection.Contains(address))
        {
            return string.Empty;
        }

        if (_selection.Top == _selection.Bottom && _selection.Left == _selection.Right)
        {
            return "selected";
        }

        var classes = "range-selected";
        if (address.Row == _selection.Top) classes += " range-top";
        if (address.Row == _selection.Bottom) classes += " range-bottom";
        if (address.Column == _selection.Left) classes += " range-left";
        if (address.Column == _selection.Right) classes += " range-right";
        return classes;
    }

    private void BeginSelectionDrag(CellAddress address)
    {
        _dragOrigin = address;
        _dragExtendedSelection = false;
    }

    private void ExtendSelectionDrag(CellAddress address)
    {
        if (_dragOrigin is { } origin)
        {
            _dragExtendedSelection |= origin != address;
            _selection = CellRange.Between(origin, address);
        }
    }

    // Mouse-up ends the drag before the click decides whether to keep the range.
    private void EndSelectionDrag() => _dragOrigin = null;

    private Task SelectCellAsync(CellAddress address)
    {
        ActivateCell(address, _dragExtendedSelection ? _selection : null);
        return FocusActiveCellAsync();
    }

    private void ActivateCell(CellAddress address, CellRange? selection = null)
    {
        _activeAddress = address;
        _selection = selection ?? CellRange.Between(address, address);
        _editingAddress = null;
        _formulaText = ActiveCellText;
    }

    private Task HandleCellKeyDownAsync(KeyboardEventArgs args) => args.Key switch
    {
        "ArrowUp" => MoveAsync(rowOffset: -1),
        "ArrowDown" => MoveAsync(rowOffset: 1),
        "ArrowLeft" => MoveAsync(columnOffset: -1),
        "ArrowRight" => MoveAsync(columnOffset: 1),
        "Enter" or "Tab" => HandleFormulaKeyDownAsync(args),
        "F2" => EditFromGridAsync(ActiveCellText),
        "Backspace" or "Delete" => EditFromGridAsync(string.Empty),
        _ when args.Key.Length == 1 && !args.CtrlKey && !args.MetaKey && !args.AltKey
            => EditFromGridAsync(args.Key),
        _ => Task.CompletedTask,
    };

    private Task HandleFormulaKeyDownAsync(KeyboardEventArgs args)
    {
        var direction = args.ShiftKey ? -1 : 1;
        return args.Key switch
        {
            "Enter" => MoveAsync(rowOffset: direction),
            "Tab" => MoveTabAsync(direction),
            _ => Task.CompletedTask,
        };
    }

    private async Task MoveAsync(int rowOffset = 0, int columnOffset = 0)
    {
        await CommitEditAsync();
        var row = Math.Clamp(_activeAddress.Row + rowOffset, 0, _sheet.RowCount - 1);
        var column = Math.Clamp(_activeAddress.Column + columnOffset, 0, _sheet.ColumnCount - 1);
        ActivateCell(new CellAddress(row, column));
        _focusCellAfterRender = true;
    }

    private async Task MoveTabAsync(int direction)
    {
        await CommitEditAsync();
        var columns = _sheet.ColumnCount;
        var index = _activeAddress.Row * columns + _activeAddress.Column;
        var nextIndex = Math.Clamp(index + direction, 0, _sheet.RowCount * columns - 1);
        ActivateCell(new CellAddress(nextIndex / columns, nextIndex % columns));
        _focusCellAfterRender = true;
    }

    private async Task EditFromGridAsync(string text)
    {
        BeginEdit(text);
        await JS.InvokeVoidAsync("spreadsheet.focusFormula");
    }

    private void BeginFormulaEdit()
    {
        if (_editingAddress is null)
        {
            BeginEdit(ActiveCellText);
        }
    }

    private void BeginEdit(string text)
    {
        _editingAddress = _activeAddress;
        _formulaText = text;
    }

    private void UpdateFormulaText(ChangeEventArgs args)
    {
        var text = args.Value?.ToString() ?? string.Empty;
        _formulaText = text.StartsWith('=')
            ? Regex.Replace(text, @"\b[a-z]+\d+\b", match => match.Value.ToUpperInvariant(), RegexOptions.IgnoreCase)
            : text;
    }

    private async Task CommitEditAsync()
    {
        if (_editingAddress is not { } address)
        {
            return;
        }

        var cell = GetCell(address);
        if (_formulaText.Length > MaxCellTextLength)
        {
            _formulaText = cell.Text ?? string.Empty;
            _editingAddress = null;
            return;
        }

        _sheet.SetCellText(cell, _formulaText);
        _editingAddress = null;
        await SaveToBrowserAsync();
    }

    private async Task ChangeColorAsync(ChangeEventArgs args)
    {
        var rgb = args.Value?.ToString()?.TrimStart('#');
        if (!uint.TryParse("ff" + rgb, NumberStyles.HexNumber, null, out var color))
        {
            return;
        }

        var cells = _selection.Addresses().Select(GetCell).ToArray();
        _sheet.SetCellBGColor(cells, color);
        await SaveToBrowserAsync();
    }

    private async Task UndoAsync()
    {
        if (_sheet.Undos) _sheet.Undo();
        await SaveToBrowserAsync();
    }

    private async Task RedoAsync()
    {
        if (_sheet.Redos) _sheet.Redo();
        await SaveToBrowserAsync();
    }

    private async Task SaveToBrowserAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("spreadsheet.saveLocal", SerializeSheet());
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not save in this browser.");
        }
    }

    private Task SaveFileAsync() =>
        JS.InvokeVoidAsync("spreadsheet.download", "spreadsheet.srr_xml", SerializeSheet()).AsTask();

    private string SerializeSheet()
    {
        using var stream = new MemoryStream();
        _sheet.SaveXml(stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private async Task OpenFileAsync(InputFileChangeEventArgs args)
    {
        try
        {
            await using var source = args.File.OpenReadStream(MaxImportBytes);
            using var stream = new MemoryStream();
            await source.CopyToAsync(stream);
            stream.Position = 0;
            SpreadsheetXmlImport.LoadInto(_sheet, stream);
            ActivateCell(FirstCell);
            await SaveToBrowserAsync();
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not open spreadsheet.");
        }
    }

    private Task FocusActiveCellAsync() =>
        JS.InvokeVoidAsync("spreadsheet.focusCell", _activeAddress.Row, _activeAddress.Column).AsTask();

    private readonly record struct CellAddress(int Row, int Column);

    private readonly record struct CellRange(int Top, int Left, int Bottom, int Right)
    {
        public static CellRange Between(CellAddress first, CellAddress last) => new(
            Math.Min(first.Row, last.Row),
            Math.Min(first.Column, last.Column),
            Math.Max(first.Row, last.Row),
            Math.Max(first.Column, last.Column));

        public bool Contains(CellAddress address) =>
            address.Row >= Top && address.Row <= Bottom &&
            address.Column >= Left && address.Column <= Right;

        public IEnumerable<CellAddress> Addresses()
        {
            for (var row = Top; row <= Bottom; row++)
            {
                for (var column = Left; column <= Right; column++)
                {
                    yield return new CellAddress(row, column);
                }
            }
        }
    }
}
