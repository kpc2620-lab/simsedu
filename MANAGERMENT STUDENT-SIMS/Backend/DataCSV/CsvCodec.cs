using System.Globalization;
using System.Reflection;
using System.Text;

namespace MANAGERMENT_STUDENT_SIMS.Data;

/// <summary>A property filled at runtime (not a CSV column): never read from or written to the file.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CsvIgnoreAttribute : Attribute;

internal static class CsvCodec
{
    public static string Serialize<T>(IEnumerable<T> rows) where T : class, new()
    {
        var properties = GetProperties<T>();
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', properties.Select(p => Escape(p.Name))));

        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(',', properties.Select(p => Escape(FormatValue(p.GetValue(row))))));
        }

        return builder.ToString();
    }

    public static IReadOnlyList<T> Deserialize<T>(string csv) where T : class, new()
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return [];
        }

        var records = ParseRecords(csv);
        if (records.Count == 0)
        {
            return [];
        }

        var properties = GetProperties<T>().ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var headers = records[0];
        var result = new List<T>();

        foreach (var record in records.Skip(1))
        {
            if (record.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var item = new T();
            for (var i = 0; i < Math.Min(headers.Count, record.Count); i++)
            {
                if (properties.TryGetValue(headers[i], out var property))
                {
                    property.SetValue(item, ParseValue(record[i], property.PropertyType));
                }
            }

            result.Add(item);
        }

        return result;
    }

    private static PropertyInfo[] GetProperties<T>() => typeof(T)
        .GetProperties(BindingFlags.Instance | BindingFlags.Public)
        .Where(p => p.CanRead && p.CanWrite && !p.IsDefined(typeof(CsvIgnoreAttribute), true))
        .OrderBy(p => p.MetadataToken)
        .ToArray();

    private static string FormatValue(object? value) => value switch
    {
        null => string.Empty,
        DateTime dateTime => dateTime.ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    private static object? ParseValue(string value, Type targetType)
    {
        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (string.IsNullOrEmpty(value) && Nullable.GetUnderlyingType(targetType) is not null)
        {
            return null;
        }

        if (underlyingType == typeof(string)) return value;
        if (underlyingType == typeof(int)) return int.Parse(value, CultureInfo.InvariantCulture);
        if (underlyingType == typeof(decimal)) return decimal.Parse(value, CultureInfo.InvariantCulture);
        if (underlyingType == typeof(bool)) return bool.Parse(value);
        if (underlyingType == typeof(DateTime)) return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (underlyingType == typeof(DateOnly)) return DateOnly.Parse(value, CultureInfo.InvariantCulture);
        if (underlyingType == typeof(TimeOnly)) return TimeOnly.Parse(value, CultureInfo.InvariantCulture);
        if (underlyingType.IsEnum) return Enum.Parse(underlyingType, value, true);
        return Convert.ChangeType(value, underlyingType, CultureInfo.InvariantCulture);
    }

    private static string Escape(string value)
    {
        if (!value.ContainsAny([',', '"', '\r', '\n']))
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }

    internal static List<List<string>> ParseRecords(string csv)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var character = csv[i];
            if (inQuotes)
            {
                if (character == '"' && i + 1 < csv.Length && csv[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (character == '"')
                {
                    inQuotes = false;
                }
                else
                {
                    field.Append(character);
                }
            }
            else if (character == '"')
            {
                inQuotes = true;
            }
            else if (character == ',')
            {
                record.Add(field.ToString());
                field.Clear();
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                record.Add(field.ToString());
                field.Clear();
                records.Add(record);
                record = [];
            }
            else
            {
                field.Append(character);
            }
        }

        if (field.Length > 0 || record.Count > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }

        return records;
    }
}
