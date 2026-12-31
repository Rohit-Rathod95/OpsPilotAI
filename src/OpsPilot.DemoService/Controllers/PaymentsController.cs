using Microsoft.AspNetCore.Mvc;
using OpsPilot.DemoService.Models;
using OpsPilot.DemoService.Services;

namespace OpsPilot.DemoService.Controllers;

[ApiController]
[Route("api/payments")]
public sealed class PaymentsController : ControllerBase
{
    private readonly ServiceState _state;
    private readonly OperationalLogStore _logs;

    public PaymentsController(
        ServiceState state,
        OperationalLogStore logs)
    {
        _state = state;
        _logs = logs;
    }

    [HttpPost]
    public IActionResult CreatePayment(
        [FromBody] PaymentRequest request)
    {
        if (!_state.IsDatabaseAvailable)
        {
            _logs.Add(
                "Error",
                "DATABASE_UNAVAILABLE",
                "Payment processing failed because the database is unavailable.");

            return Problem(
                statusCode: 503,
                title: "Payment service unavailable",
                detail: "The payment database is currently unavailable.");
        }

        var paymentId = Guid.NewGuid();

        _logs.Add(
            "Information",
            "PAYMENT_PROCESSED",
            $"Simulated payment {paymentId} processed successfully.");

        return Ok(new
        {
            paymentId,
            request.CustomerId,
            request.Amount,
            status = "Success",
            simulated = true,
            timestamp = DateTimeOffset.UtcNow
        });
    }
}