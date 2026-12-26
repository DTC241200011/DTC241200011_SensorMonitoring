using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts;

namespace NotificationService;

public class AlertConsumer(
    ILogger<AlertConsumer> logger,
    IConfiguration config,
    IHubContext<AlertHub> hub) : BackgroundService
{
    private const string QueueName = "notification.alerts";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var connection = await ConnectWithRetryAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: Topology.AlertsExchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        // Queue riêng của Notification Service, bền vững để không mất cảnh báo khi service dừng
        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: QueueName,
            exchange: Topology.AlertsExchange,
            routingKey: "",
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(0, 10, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var alert = JsonSerializer.Deserialize<ThresholdExceeded>(ea.Body.Span);
                if (alert is null)
                {
                    logger.LogWarning("Invalid alert message, dropped");
                    await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
                    return;
                }

                // Đẩy realtime tới mọi client đang kết nối vào hub
                await hub.Clients.All.SendAsync("ThresholdExceeded", alert, stoppingToken);

                logger.LogInformation(
                    "Pushed alert to SignalR clients: sensor {Sensor}, value {Value} > threshold {Threshold} (reading {ReadingId})",
                    alert.SensorName, alert.Value, alert.Threshold, alert.ReadingId);

                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (JsonException ex)
            {
                logger.LogError(ex, "Malformed alert message, dropped");
                await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Pushing alert failed, message will be retried");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("NotificationService consuming queue {Queue} (bound to exchange {Exchange})",
            QueueName, Topology.AlertsExchange);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task<IConnection> ConnectWithRetryAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            HostName = config["RabbitMQ:Host"] ?? "localhost",
            Port = config.GetValue("RabbitMQ:Port", 5672),
            UserName = config["RabbitMQ:User"] ?? "guest",
            Password = config["RabbitMQ:Password"] ?? "guest",
            AutomaticRecoveryEnabled = true
        };

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var connection = await factory.CreateConnectionAsync(ct);
                logger.LogInformation("Connected to RabbitMQ at {Host}", factory.HostName);
                return connection;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("RabbitMQ not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }
}