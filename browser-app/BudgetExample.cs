using Cpts321;

namespace SpreadsheetBrowser;

internal static class BudgetExample
{
    public static void Populate(Spreadsheet sheet)
    {
        // Each array is one row, starting in column A.
        string[][] rows =
        [
            ["Project Budget"],
            ["Item", "Quantity", "Unit cost", "Total"],
            ["Hosting", "12", "15", "=B3*C3"],
            ["Domain", "1", "20", "=B4*C4"],
            ["Storage", "12", "5", "=B5*C5"],
            ["Email", "12", "6", "=B6*C6"],
            ["Monitoring", "12", "10", "=B7*C7"],
            ["Subtotal", "", "", "=D3+D4+D5+D6+D7"],
            ["Contingency", "0.1", "", "=D8*B9"],
            ["Total", "", "", "=D8+D9"],
        ];

        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                var text = rows[row][column];
                if (text.Length > 0)
                {
                    sheet.GetCell(row, column)!.Text = text;
                }
            }
        }

        const uint headerColor = 0xffc6effbU;
        const uint totalColor = 0xffcde8b7U;
        for (var column = 0; column < rows[1].Length; column++)
        {
            sheet.GetCell(1, column)!.BGColor = headerColor;
            sheet.GetCell(7, column)!.BGColor = totalColor;
            sheet.GetCell(9, column)!.BGColor = totalColor;
        }
    }
}
