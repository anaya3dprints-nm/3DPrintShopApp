using Microsoft.EntityFrameworkCore;
using ThreeDPrintStore.Data;
using ThreeDPrintStore.Services;

namespace ThreeDPrintStore.Services;

public class OrderNotificationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<OrderNotificationWorker> _logger;
    
    public OrderNotificationWorker(IServiceScopeFactory scopes, ILogger<OrderNotificationWorker> logger) 
        => (_scopes, _logger) = (scopes, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
            // Allow the application to fully initialize before starting the worker
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                
                // Validate dependencies are available
                var db = scope.ServiceProvider.GetService<ApplicationDbContext>();
                var notificationService = scope.ServiceProvider.GetService<OrderNotificationService>();
                
                if (db == null)
                {
                    _logger.LogError("ApplicationDbContext is not registered in the service provider.");
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                    continue;
                }
                
                if (notificationService == null)
                {
                    _logger.LogError("OrderNotificationService is not registered in the service provider.");
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                    continue;
                }

                var now = DateTime.UtcNow;
                var ids = await db.OrderNotifications.AsNoTracking()
                    .Where(n => n.SentAtUtc == null &&
                        (n.NextAttemptAtUtc == null || n.NextAttemptAtUtc <= now) &&
                        (n.SendingUntilUtc == null || n.SendingUntilUtc > now))  // Fixed: should be > not <
                    .OrderBy(n => n.CreatedAtUtc)
                    .Select(n => n.Id)
                    .Take(20)
                    .ToListAsync(stoppingToken);
                
                foreach (var id in ids)
                {
                    try
                    {
                        await notificationService.SendAsync(id);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to send notification {NotificationId}.", id);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Order notification worker encountered an error. It will retry in 30 seconds.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("Order notification worker stopped.");
    }
}

