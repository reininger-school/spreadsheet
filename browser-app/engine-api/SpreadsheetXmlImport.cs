using Cpts321;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

internal static class SpreadsheetXmlImport
{
    private const long MaxCharacters = 10_000_000;

    public static void LoadInto(Spreadsheet sheet, Stream source)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            CloseInput = false,
        };

        XDocument document;
        using (var reader = XmlReader.Create(source, settings))
        {
            document = XDocument.Load(reader);
        }

        XElement root = document.Root ?? throw new XmlException("The spreadsheet XML has no root element.");
        if (root.Name != "Spreadsheet")
        {
            throw new XmlException("The document root must be Spreadsheet.");
        }

        using var sanitized = new MemoryStream();
        var cellColors = new List<(int Row, int Column, uint Color)>();
        var writerSettings = new XmlWriterSettings { Encoding = Encoding.UTF8, CloseOutput = false };
        using (var writer = XmlWriter.Create(sanitized, writerSettings))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("Spreadsheet");

            foreach (XElement element in root.Elements())
            {
                if (element.Name != "Cell")
                {
                    throw new XmlException("Unexpected element in spreadsheet XML.");
                }

                int row = ParseCoordinate(element, "RowIndex", sheet.RowCount);
                int column = ParseCoordinate(element, "ColumnIndex", sheet.ColumnCount);
                string text = string.Empty;
                uint color = 0xffffffffU;

                foreach (XElement property in element.Elements())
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

                cellColors.Add((row, column, color));

                writer.WriteStartElement("Cell");
                writer.WriteAttributeString("RowIndex", row.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("ColumnIndex", column.ToString(CultureInfo.InvariantCulture));
                writer.WriteElementString("text", text);
                writer.WriteElementString("bGColor", color.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndDocument();
        }

        sanitized.Position = 0;
        sheet.LoadXml(sanitized);
        foreach (var cellColor in cellColors)
        {
            sheet.GetCell(cellColor.Row, cellColor.Column).BGColor = cellColor.Color;
        }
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
}
