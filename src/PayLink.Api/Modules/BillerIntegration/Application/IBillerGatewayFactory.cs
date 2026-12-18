// Logical purpose: Factory interface that returns the adapter for a biller code.
// Business purpose: Payments and Inquiries ask "give me the gateway for this biller" and never name a concrete class.

namespace PayLink.Api.Modules.BillerIntegration.Application;

public interface IBillerGatewayFactory
{
    // Returns null when no adapter is registered for that code.
    IBillerGateway? GetFor(string billerCode);
}