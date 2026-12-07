using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MANAGERMENT_STUDENT_SIMS.Controllers;

/// <summary>
/// VNPay callbacks. Both endpoints trust only the vnp_SecureHash signature, never the login session.
/// IPN (server-to-server) is the authoritative confirmation; the Return URL also applies the same signed result so the
/// sandbox works on localhost, where VNPay cannot reach the IPN. Processing is idempotent per order.
/// </summary>
[AllowAnonymous]
public sealed class PaymentsController(OnlinePaymentService payments) : Controller
{
    [HttpGet]
    public async Task<IActionResult> VnPayReturn(CancellationToken token)
    {
        var outcome = await payments.HandleCallbackAsync(Request.Query.Select(x => new KeyValuePair<string, string>(x.Key, x.Value.ToString())), "Return URL", token);
        return View(outcome);
    }

    // Configure this URL as the IPN URL in the VNPay merchant portal (needs a public HTTPS domain).
    [HttpGet]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> VnPayIpn(CancellationToken token)
    {
        try
        {
            var outcome = await payments.HandleCallbackAsync(Request.Query.Select(x => new KeyValuePair<string, string>(x.Key, x.Value.ToString())), "IPN", token);
            return Json(new { RspCode = outcome.RspCode, Message = outcome.Message });
        }
        catch (Exception)
        {
            return Json(new { RspCode = "99", Message = "Unknown error" });
        }
    }
}
