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
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: Topology.ReadingsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        // Mỗi lần chỉ nhận tối đa 10 tin chưa xử lý xong
        await channel.BasicQosAsync(0, 10, false, stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<ReadingReceived>(ea.Body.Span);
                if (message is null)
                {
                    logger.LogWarning("Invalid message, dropped");
                    await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
                    return;
                }

                await ProcessAsync(message, stoppingToken);
                await channel.BasicAckAsync(ea.DeliveryTag, false, stoppingToken);
            }
            catch (JsonException ex)
            {
                logger.LogError(ex, "Malformed message, dropped");
                await channel.BasicNackAsync(ea.DeliveryTag, false, false, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Lỗi tạm thời (ví dụ DB chưa sẵn sàng): trả tin về hàng đợi để xử lý lại
                logger.LogError(ex, "Processing failed, message will be retried");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                await channel.BasicNackAsync(ea.DeliveryTag, false, true, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: Topology.ReadingsQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        logger.LogInformation("MonitorWorker consuming queue {Queue}", Topology.ReadingsQueue);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task ProcessAsync(ReadingReceived msg, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Tin có thể được giao lại: bỏ qua nếu đã lưu
        if (await db.Readings.AnyAsync(r => r.Id == msg.ReadingId, ct))
        {
            logger.LogWarning("Reading {ReadingId} already stored, skipped", msg.ReadingId);
            return;
        }

        var sensor = await db.Sensors.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == msg.SensorId, ct);
        if (sensor is null)
        {
            logger.LogWarning("Sensor {SensorId} not found, reading {ReadingId} dropped",
                msg.SensorId, msg.ReadingId);
            return;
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

        if (isAlert)
            logger.LogWarning("ALERT sensor {Sensor}: value {Value} > threshold {Threshold} (reading {ReadingId})",
                sensor.Name, msg.Value, sensor.Threshold, msg.ReadingId);
        else
            logger.LogInformation("Saved reading {ReadingId} of sensor {Sensor}: {Value} (normal)",
                msg.ReadingId, sensor.Name, msg.Value);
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