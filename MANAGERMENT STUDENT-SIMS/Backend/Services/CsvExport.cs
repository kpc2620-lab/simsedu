using System.Text;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>
/// Bytes for a downloaded CSV file. Excel only reads a CSV as UTF-8 when the file starts with the UTF-8 BOM;
/// without it Vietnamese text is shown broken, for example "Chiáº¿n" instead of "Chiến".
/// Note: Encoding.GetBytes never writes the BOM, even for new UTF8Encoding(true), so it is added here.
/// </summary>
public static class CsvExport
{
    public static byte[] Utf8WithBom(string csv)
    {
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(csv);
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);
        return bytes;
    }
}
