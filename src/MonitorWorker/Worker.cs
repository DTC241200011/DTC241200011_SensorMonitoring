using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts;
using Shared.Data;

namespace MonitorWorker;

public class Worker(
    ILogger<Worker> logger,
    IConfiguration config,
    IDbContextFactory<SensorDbContext> dbFactory) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var connection = await ConnectWithRetryAsync(stoppingToken);
        await using var consumeChannel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
        await using var publishChannel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await consumeChannel.QueueDeclareAsync(
            queue: Topology.ReadingsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        // Exchange fanout: mọi queue gắn vào đều nhận được bản sao của sự kiện cảnh báo
        await publishChannel.ExchangeDeclareAsync(
            exchange: Topology.AlertsExchange,
            type: ExchangeType.Fanout,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        // Mỗi lần chỉ nhận tối đa 10 tin chưa xử lý xong
        await consumeChannel.BasicQosAsync(0, 10, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(consumeChannel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<ReadingReceived>(ea.Body.Span);
                if (message is null)
                {
                    logger.LogWarning("Invalid message, dropped");
                    await consumeChannel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
                    return;
                }

                var alert = await ProcessAsync(message, stoppingToken);
                if (alert is not null)
                    await PublishAlertAsync(publishChannel, alert, stoppingToken);

                // Chỉ ack khi đã lưu DB và phát xong cảnh báo
                await consumeChannel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (JsonException ex)
            {
                logger.LogError(ex, "Malformed message, dropped");
                await consumeChannel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Lỗi tạm thời (ví dụ DB chưa sẵn sàng): trả tin về hàng đợi để xử lý lại
                logger.LogError(ex, "Processing failed, message will be retried");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                await consumeChannel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
        };

        await consumeChannel.BasicConsumeAsync(
            queue: Topology.ReadingsQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("MonitorWorker consuming queue {Queue}, publishing alerts to exchange {Exchange}",
            Topology.ReadingsQueue, Topology.AlertsExchange);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    // Trả về sự kiện cảnh báo nếu giá trị vượt ngưỡng, ngược lại trả về null
    private async Task<ThresholdExceeded?> ProcessAsync(ReadingReceived msg, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var sensor = await db.Sensors.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == msg.SensorId, ct);
        if (sensor is null)
        {
            logger.LogWarning("Sensor {SensorId} not found, reading {ReadingId} dropped",
                msg.SensorId, msg.ReadingId);
            return null;
        }

        // Tin có thể được giao lại: không lưu lần nữa,
        // nhưng nếu đó là cảnh báo thì vẫn phát lại để không bị mất cảnh báo
        var existing = await db.Readings.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == msg.ReadingId, ct);
        if (existing is not null)
        {
            logger.LogWarning("Reading {ReadingId} already stored, skipped saving", msg.ReadingId);
            return existing.IsAlert ? ToAlert(msg, sensor) : null;
        }

        var isAlert = msg.Value > sensor.Threshold;

        db.Readings.Add(new Reading
        {
            Id = msg.ReadingId,
            SensorId = msg.SensorId,
            Timestamp = msg.Timestamp.ToUniversalTime(),
            Value = msg.Value,
            IsAlert = isAlert
        });
        await db.SaveChangesAsync(ct);

        if (!isAlert)
        {
            logger.LogInformation("Saved reading {ReadingId} of sensor {Sensor}: {Value} (normal)",
                msg.ReadingId, sensor.Name, msg.Value);
            return null;
        }

        return ToAlert(msg, sensor);
    }

    private static ThresholdExceeded ToAlert(ReadingReceived msg, Sensor sensor) =>
        new(msg.ReadingId, msg.SensorId, sensor.Name, msg.Timestamp, msg.Value, sensor.Threshold);

    private async Task PublishAlertAsync(IChannel channel, ThresholdExceeded alert, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(alert);
        var props = new BasicProperties { Persistent = true, ContentType = "application/json" };

        await channel.BasicPublishAsync(
            exchange: Topology.AlertsExchange,
            routingKey: "",
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: ct);

        logger.LogWarning("ALERT sensor {Sensor}: value {Value} > threshold {Threshold} (reading {ReadingId}), event published",
            alert.SensorName, alert.Value, alert.Threshold, alert.ReadingId);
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