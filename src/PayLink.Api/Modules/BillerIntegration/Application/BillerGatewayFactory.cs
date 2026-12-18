// Logical purpose: Factory implementation. Builds a lookup of every registered adapter by biller code.
// Business purpose: Adding a biller = register one new adapter, nothing else changes (NFR-4).

namespace PayLink.Api.Modules.BillerIntegration.Application;

public sealed class BillerGatewayFactory : IBillerGatewayFactory
{
    private readonly Dictionary<string, IBillerGateway> _byCode;

    public BillerGatewayFactory(IEnumerable<IBillerGateway> gateways)
    {
        _byCode = gateways.ToDictionary(g => g.BillerCode, StringComparer.OrdinalIgnoreCase);
    }

    public IBillerGateway? GetFor(string billerCode) => _byCode.GetValueOrDefault(billerCode);
}