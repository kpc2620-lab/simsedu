using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace MANAGERMENT_STUDENT_SIMS.Services;

/// <summary>Settings from the "VnPay" section. TmnCode and HashSecret are secrets: keep them out of source control.</summary>
public sealed class VnPayOptions
{
    public string BaseUrl { get; set; } = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html";
    public string TmnCode { get; set; } = string.Empty;
    public string HashSecret { get; set; } = string.Empty;
    public string Version { get; set; } = "2.1.0";
    public int ExpireMinutes { get; set; } = 15;
}

/// <summary>
/// VNPay payment gateway, API version 2.1.0: builds the signed payment URL and verifies the signature VNPay puts on
/// the Return URL and IPN calls (HMAC-SHA512 over the URL-encoded, key-sorted vnp_* parameters).
/// </summary>
public sealed class VnPayService(Microsoft.Extensions.Options.IOptions<VnPayOptions> options)
{
    private readonly VnPayOptions settings = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(settings.TmnCode) && !string.IsNullOrWhiteSpace(settings.HashSecret);

    public string BuildPaymentUrl(string txnRef, decimal amount, string orderInfo, string clientIp, string returnUrl, DateTime createdAtUtc)
    {
        if (!IsConfigured) throw new InvalidOperationException("VNPay is not configured (TmnCode, HashSecret).");
        var created = ToVietnamTime(createdAtUtc);
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["vnp_Version"] = settings.Version,
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = settings.TmnCode,
            // VNPay expects the amount in VND multiplied by 100, as an integer.
            ["vnp_Amount"] = ((long)decimal.Round(amount * 100, 0)).ToString(CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_TxnRef"] = txnRef,
            ["vnp_OrderInfo"] = orderInfo,
            ["vnp_OrderType"] = "other",
            ["vnp_Locale"] = "vn",
            ["vnp_ReturnUrl"] = returnUrl,
            ["vnp_IpAddr"] = clientIp,
            ["vnp_CreateDate"] = created.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
            ["vnp_ExpireDate"] = created.AddMinutes(settings.ExpireMinutes).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
        };
        var query = Encode(data);
        return $"{settings.BaseUrl}?{query}&vnp_SecureHash={Sign(query)}";
    }

    /// <summary>True when the vnp_* parameters carry a valid vnp_SecureHash for this merchant.</summary>
    public bool IsValidSignature(IEnumerable<KeyValuePair<string, string>> parameters)
    {
        if (!IsConfigured) return false;
        var list = parameters.ToList();
        var received = list.FirstOrDefault(x => x.Key == "vnp_SecureHash").Value;
        if (string.IsNullOrEmpty(received)) return false;
        var data = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in list)
            if (key.StartsWith("vnp_", StringComparison.Ordinal) && key is not ("vnp_SecureHash" or "vnp_SecureHashType"))
                data[key] = value;
        var expected = Sign(Encode(data));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected.ToLowerInvariant()),
            Encoding.ASCII.GetBytes(received.ToLowerInvariant()));
    }

    // Same encoding as VNPay's .NET sample: WebUtility.UrlEncode on keys and values, empty values skipped.
    private static string Encode(SortedDictionary<string, string> data) => string.Join('&', data
        .Where(x => !string.IsNullOrEmpty(x.Value))
        .Select(x => $"{WebUtility.UrlEncode(x.Key)}={WebUtility.UrlEncode(x.Value)}"));

    private string Sign(string data)
    {
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(settings.HashSecret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
    }

    private static DateTime ToVietnamTime(DateTime utc)
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
        {
            try { return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(id)); }
            catch (TimeZoneNotFoundException) { }
        }
        return utc.AddHours(7);
    }
}
