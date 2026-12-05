using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Controllers;

[AllowAnonymous]
public sealed class DevelopmentSmtpTestController(
    IWebHostEnvironment environment,
    IAccountEmailSender emailSender,
    ILogger<DevelopmentSmtpTestController> logger) : Controller
{
    private static int _sendAttempted;

    [HttpGet("/_dev/smtp-test")]
    public IActionResult Index()
    {
        if (!IsLocalDevelopmentRequest()) return NotFound();
        return View(new DevelopmentSmtpTestViewModel());
    }

    [HttpPost("/_dev/smtp-test"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Send(DevelopmentSmtpTestViewModel model)
    {
        if (!IsLocalDevelopmentRequest()) return NotFound();
        if (!ModelState.IsValid) return View("Index", model);
        if (Interlocked.Exchange(ref _sendAttempted, 1) != 0)
        {
            ModelState.AddModelError(string.Empty, "A test email has already been attempted in this app process. Restart the development app to allow one more attempt.");
            return View("Index", model);
        }

        try
        {
            await emailSender.SendAsync(
                model.Recipient,
                "TaskFlow SMTP test",
                "<p>This is a test message sent from the local TaskFlow development application.</p>");
            ViewBag.StatusMessage = "The SMTP server accepted the test message. This does not confirm inbox delivery.";
        }
        catch (Exception exception)
        {
            logger.LogError("Development SMTP test failed. Failure type: {FailureType}.", exception.GetType().Name);
            ModelState.AddModelError(string.Empty, "The test message could not be sent. Check the development logs for a safe failure summary.");
        }

        return View("Index", model);
    }

    private bool IsLocalDevelopmentRequest() =>
        environment.IsDevelopment() &&
        HttpContext.Connection.RemoteIpAddress is { } remoteAddress &&
        IPAddress.IsLoopback(remoteAddress);
}

public sealed class DevelopmentSmtpTestViewModel
{
    [Required, EmailAddress]
    public string Recipient { get; set; } = string.Empty;
}
