// Logical purpose: Command Invoker (BackgroundService) that builds and executes ReQueryPaymentCommand objects.
// Business purpose: Polls for Unknown payments due at 1, 5, and 15 minutes and runs one ReQueryPaymentCommand
//                   per due payment so re-query attempts are isolated, logged, and restart-safe (FR-13, US-29, D-28).

namespace PayLink.Api.Modules.BillerIntegration.Application.Commands;

public sealed class UnknownPaymentReQueryJob : BackgroundService
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UnknownPaymentReQueryJob> _logger;
    private readonly TimeSpan _pollInterval;

    public UnknownPaymentReQueryJob(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<UnknownPaymentReQueryJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configuredSeconds = configuration.GetValue<int?>("ReQuery:PollIntervalSeconds");
        _pollInterval = configuredSeconds is > 0
            ? TimeSpan.FromSeconds(configuredSeconds.Value)
            : DefaultPollInterval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollInterval, stoppingToken);
                await RunOnceAsync(DateTime.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Transient DB or network errors must not crash the host.
                _logger.LogError(ex, "Unknown payment re-query sweep failed.");
            }
        }
    }

    public async Task<int> RunOnceAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IReQueryCommandStore>();
        var gateways = scope.ServiceProvider.GetRequiredService<IBillerGatewayFactory>();
        var commandLogger = scope.ServiceProvider.GetRequiredService<ILogger<ReQueryPaymentCommand>>();

        var due = await store.GetDueReQueriesAsync(utcNow, cancellationToken);
        var commands = due
            .Select(item => (IBillerCommand)new ReQueryPaymentCommand(
                item.PaymentId,
                item.AttemptNo,
                store,
                gateways,
                commandLogger))
            .ToList();

        foreach (var command in commands)
        {
            await command.ExecuteAsync(cancellationToken);
        }

        return commands.Count;
    }
}
