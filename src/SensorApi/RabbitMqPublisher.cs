using System.Text.Json;
using RabbitMQ.Client;
using Shared.Contracts;

namespace SensorApi;

public sealed class RabbitMqPublisher(IConfiguration config, ILogger<RabbitMqPublisher> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    private async Task<IConnection> GetConnectionAsync()
    {
        if (_connection is { IsOpen: true }) return _connection;

        await _lock.WaitAsync();
        try
        {
            if (_connection is { IsOpen: true }) return _connection;

            var factory = new ConnectionFactory
            {
                HostName = config["RabbitMQ:Host"] ?? "localhost",
                Port = config.GetValue("RabbitMQ:Port", 5672),
                UserName = config["RabbitMQ:User"] ?? "guest",
                Password = config["RabbitMQ:Password"] ?? "guest",
                AutomaticRecoveryEnabled = true
            };

            _connection = await factory.CreateConnectionAsync();
            logger.LogInformation("Connected to RabbitMQ at {Host}", factory.HostName);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task PublishReadingAsync(ReadingReceived message)
    {
        var connection = await GetConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        // Queue bền vững: dữ liệu vẫn còn khi RabbitMQ hoặc Worker khởi động lại
        await channel.QueueDeclareAsync(
            queue: Topology.ReadingsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false);

        var body = JsonSerializer.SerializeToUtf8Bytes(message);
        var props = new BasicProperties { Persistent = true, ContentType = "application/json" };

        await channel.BasicPublishAsync(
            exchange: "",
            routingKey: Topology.ReadingsQueue,
            mandatory: false,
            basicProperties: props,
            body: body);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        _lock.Dispose();
    }
}