using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DBI.ModbusSlave.Core;

public sealed class CsvFormatException(int line, string column, string message)
    : Exception($"Line {line}, column {column}: {message}")
{
    public int Line { get; } = line;
    public string Column { get; } = column;
}

/// <summary>RFC 4180-style register map CSV import/export using invariant numbers.</summary>
public static class RegisterMapCsv
{
    public const string Header = "area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description";
    private static readonly string[] Columns = Header.Split(',');
    private static readonly JsonSerializerOptions ElementOptions = new();

    public static string Export(ProfileDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var text = new StringBuilder(Header).Append("\r\n");
        foreach (var value in device.Values.OrderBy(item => item.Area).ThenBy(item => item.Address))
        {
            string initial = value.Initial.ValueKind switch
            {
                JsonValueKind.True => "1",
                JsonValueKind.False => "0",
                JsonValueKind.Number when value.Initial.TryGetDecimal(out decimal number) => number.ToString(CultureInfo.InvariantCulture),
                _ => "0"
            };
            string[] fields =
            [
                Camel(value.Area.ToString()),
                value.Address.ToString(CultureInfo.InvariantCulture),
                value.Name,
                Camel(value.Type.ToString()),
                value.WordOrder.ToString(),
                Camel(value.Access.ToString()),
                initial,
                value.Scale.ToString(CultureInfo.InvariantCulture),
                value.Offset.ToString(CultureInfo.InvariantCulture),
                value.Unit,
                value.Format,
                value.Description
            ];
            text.AppendLine(string.Join(',', fields.Select(Escape)));
        }
        return text.ToString();
    }

    public static IReadOnlyList<ProfileValue> Parse(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);
        csv = csv.TrimStart('\uFEFF');
        var lines = ReadRows(csv);
        if (lines.Count == 0) throw new CsvFormatException(1, "header", "The file is empty.");
        string[] header = lines[0].Fields.Select(field => field.Trim()).ToArray();
        if (header.Length != Columns.Length || !header.SequenceEqual(Columns, StringComparer.OrdinalIgnoreCase))
            throw new CsvFormatException(lines[0].Line, "header", "Expected: " + Header);
        var values = new List<ProfileValue>();
        for (int i = 1; i < lines.Count; i++)
        {
            var row = lines[i];
            if (row.Fields.All(field => field.Trim().Length == 0)) continue;
            if (row.Fields.Length != Columns.Length)
                throw new CsvFormatException(row.Line, "row", $"Expected {Columns.Length} fields but found {row.Fields.Length}.");
            values.Add(ParseRow(row, header));
        }
        return values;
    }

    private static ProfileValue ParseRow((int Line, string[] Fields) row, string[] header)
    {
        string Get(string name) => row.Fields[Array.FindIndex(header, item => item.Equals(name, StringComparison.OrdinalIgnoreCase))].Trim();
        string areaText = Get("area");
        if (!Enum.TryParse<ModbusArea>(areaText, true, out var area) || !Enum.IsDefined(area))
            throw new CsvFormatException(row.Line, "area", $"'{areaText}' is not one of coils, discreteInputs, holdingRegisters, inputRegisters.");
        string addressText = Get("address");
        if (!int.TryParse(addressText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int address) || address is < 0 or > 65535)
            throw new CsvFormatException(row.Line, "address", $"'{addressText}' is not a valid address (0-65535).");
        string name = Get("name");
        if (name.Length == 0) throw new CsvFormatException(row.Line, "name", "Value name is required.");
        string typeText = Get("type");
        if (!Enum.TryParse<DataType>(typeText, true, out var type) || !Enum.IsDefined(type))
            throw new CsvFormatException(row.Line, "type", $"'{typeText}' is not a valid data type.");
        bool bits = SlaveDevice.IsBit(area);
        if (bits != (type == DataType.Bool))
            throw new CsvFormatException(row.Line, "type", bits ? "Bit areas require bool." : "Register areas cannot use bool.");
        string orderText = Get("wordOrder");
        WordOrder order = WordOrder.ABCD;
        if (orderText.Length > 0 && (!Enum.TryParse(orderText, true, out order) || !Enum.IsDefined(order)))
            throw new CsvFormatException(row.Line, "wordOrder", $"'{orderText}' is not ABCD, DCBA, BADC or CDAB.");
        string accessText = Get("access");
        AccessMode access = AccessMode.ReadWrite;
        if (accessText.Length > 0 && (!Enum.TryParse(accessText, true, out access) || !Enum.IsDefined(access)))
            throw new CsvFormatException(row.Line, "access", $"'{accessText}' is not readWrite, readOnly or writeOnly.");
        string initialText = Get("initial");
        JsonElement initial;
        if (type == DataType.Bool)
        {
            initial = initialText.ToLowerInvariant() switch
            {
                "" or "0" or "false" => JsonSerializer.SerializeToElement(false, ElementOptions),
                "1" or "true" => JsonSerializer.SerializeToElement(true, ElementOptions),
                _ => throw new CsvFormatException(row.Line, "initial", $"'{initialText}' is not a bool (use 0 or 1).")
            };
        }
        else
        {
            decimal number = decimal.Zero;
            if (initialText.Length > 0 && !decimal.TryParse(initialText, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                throw new CsvFormatException(row.Line, "initial", $"'{initialText}' is not a number.");
            initial = JsonSerializer.SerializeToElement(number, ElementOptions);
        }
        decimal scale = ParseDecimal(Get("scale"), 1, row.Line, "scale");
        decimal offset = ParseDecimal(Get("offset"), 0, row.Line, "offset");
        if (scale == 0) throw new CsvFormatException(row.Line, "scale", "Scale must not be zero.");
        return new ProfileValue
        {
            Area = area,
            Address = address,
            Name = name,
            Type = type,
            WordOrder = order,
            Access = access,
            Initial = initial,
            Scale = scale,
            Offset = offset,
            Unit = Get("unit"),
            Format = Get("format"),
            Description = Get("description")
        };
    }

    private static decimal ParseDecimal(string text, decimal fallback, int line, string column)
    {
        if (text.Length == 0) return fallback;
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value))
            throw new CsvFormatException(line, column, $"'{text}' is not a number.");
        return value;
    }

    private static List<(int Line, string[] Fields)> ReadRows(string csv)
    {
        var rows = new List<(int, string[])>();
        int line = 1;
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < csv.Length; i++)
        {
            char c = csv[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else quoted = false;
                }
                else
                {
                    if (c == '\n') line++;
                    field.Append(c);
                }
            }
            else if (c == '"')
                quoted = true;
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                fields.Add(field.ToString());
                field.Clear();
                rows.Add((line, [.. fields]));
                fields.Clear();
                line++;
            }
            else
                field.Append(c);
        }
        if (quoted) throw new CsvFormatException(line, "row", "Unterminated quoted field.");
        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            rows.Add((line, [.. fields]));
        }
        return rows;
    }

    private static string Escape(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? '"' + value.Replace("\"", "\"\"") + '"' : value;

    private static string Camel(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}
