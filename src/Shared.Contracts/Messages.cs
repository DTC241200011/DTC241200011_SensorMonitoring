namespace Shared.Contracts;

// Request body của Sensor API
public record CreateSensorRequest(string Name, string Type, double Threshold);
public record SensorReadingRequest(DateTimeOffset? Timestamp, double Value);

// Message đi qua RabbitMQ
public record ReadingReceived(Guid ReadingId, Guid SensorId, DateTimeOffset Timestamp, double Value);

public record ThresholdExceeded(
    Guid ReadingId,
    Guid SensorId,
    string SensorName,
    DateTimeOffset Timestamp,
    double Value,
    double Threshold);

// Tên queue / exchange dùng chung giữa các service
public static class Topology
{
    public const string ReadingsQueue = "sensor.readings";   // Sensor API -> Monitor Worker
    public const string AlertsExchange = "sensor.alerts";    // Monitor Worker -> Notification Service
}