using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Cpts321;

internal static class SpreadsheetXmlImport
{
    private const long MaxCharacters = 10_000_000;

    public static void LoadInto(Spreadsheet sheet, Stream source)
    {
        var root = ReadSpreadsheetRoot(source);
        using var sanitized = new MemoryStream();
        var cellColors = new List<(int Row, int Column, uint Color)>();
        var writerSettings = new XmlWriterSettings { Encoding = Encoding.UTF8, CloseOutput = false };
        using (var writer = XmlWriter.Create(sanitized, writerSettings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("Spreadsheet");

            foreach (XElement element in root.Elements())
            {
                var cell = ReadCell(element, sheet);
                cellColors.Add((cell.Row, cell.Column, cell.Color));

                writer.WriteStartElement("Cell");
                writer.WriteAttributeString("RowIndex", cell.Row.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("ColumnIndex", cell.Column.ToString(CultureInfo.InvariantCulture));
                writer.WriteElementString("text", cell.Text);
                writer.WriteElementString("bGColor", cell.Color.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndDocument();
        }

        sanitized.Position = 0;
        sheet.LoadXml(sanitized);

        // The legacy reader can skip a color element immediately after the text.
        foreach (var cellColor in cellColors)
        {
            sheet.GetCell(cellColor.Row, cellColor.Column).BGColor = cellColor.Color;
        }
    }

    private static XElement ReadSpreadsheetRoot(Stream source)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            CloseInput = false,
        };

        using var reader = XmlReader.Create(source, settings);
        var root = XDocument.Load(reader).Root ?? throw new XmlException("The spreadsheet XML has no root element.");
        if (root.Name != "Spreadsheet")
        {
            throw new XmlException("The document root must be Spreadsheet.");
        }

        return root;
    }

    private static ImportedCell ReadCell(XElement element, Spreadsheet sheet)
    {
        if (element.Name != "Cell")
        {
            throw new XmlException("Unexpected element in spreadsheet XML.");
        }

        var row = ParseCoordinate(element, "RowIndex", sheet.RowCount);
        var column = ParseCoordinate(element, "ColumnIndex", sheet.ColumnCount);
        var text = string.Empty;
        var color = 0xffffffffU;

        foreach (var property in element.Elements())
        {
            if (property.Name == "text")
            {
                text = property.Value;
            }
            else if (property.Name == "bGColor")
            {
                if (!uint.TryParse(property.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out color))
                {
                    throw new XmlException("Cell background color is invalid.");
                }
            }
            else
            {
                throw new XmlException("Unexpected cell property in spreadsheet XML.");
            }
        }

        return new ImportedCell(row, column, text, color);
    }

    private static int ParseCoordinate(XElement cell, string name, int limit)
    {
        if (!int.TryParse(cell.Attribute(name)?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            || value < 0 || value >= limit)
        {
            throw new XmlException($"Cell {name} is missing or out of range.");
        }

        return value;
    }

    private readonly record struct ImportedCell(int Row, int Column, string Text, uint Color);
}
