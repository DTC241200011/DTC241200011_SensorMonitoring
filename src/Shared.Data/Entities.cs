namespace Shared.Data;

public class Sensor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public double Threshold { get; set; }
    public List<Reading> Readings { get; set; } = new();
}

public class Reading
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SensorId { get; set; }
    public Sensor? Sensor { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public double Value { get; set; }
    public bool IsAlert { get; set; }   // trạng thái cảnh báo
}