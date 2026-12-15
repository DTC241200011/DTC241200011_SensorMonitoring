using Microsoft.EntityFrameworkCore;
using Shared.Contracts;
using Shared.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<SensorDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

var app = builder.Build();

// SensorApi tạo bảng; chờ PostgreSQL sẵn sàng (thử lại tối đa 10 lần)
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SensorDbContext>();
    var logger = app.Services.GetRequiredService<ILogger<Program>>();
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await db.Database.EnsureCreatedAsync();
            logger.LogInformation("Database ready");
            break;
        }
        catch (Exception ex) when (attempt < 10)
        {
            logger.LogWarning("Database not ready (attempt {Attempt}): {Message}", attempt, ex.Message);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 1. Đăng ký cảm biến
app.MapPost("/sensors", async (CreateSensorRequest req, SensorDbContext db, ILogger<Program> logger) =>
{
    if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.Type))
        return Results.BadRequest(new { error = "Name và Type là bắt buộc" });

    var sensor = new Sensor
    {
        Name = req.Name.Trim(),
        Type = req.Type.Trim(),
        Threshold = req.Threshold
    };
    db.Sensors.Add(sensor);
    await db.SaveChangesAsync();

    logger.LogInformation("Registered sensor {SensorId} ({Name}), threshold {Threshold}",
        sensor.Id, sensor.Name, sensor.Threshold);

    return Results.Created($"/sensors/{sensor.Id}",
        new { sensor.Id, sensor.Name, sensor.Type, sensor.Threshold });
});

// 2. Danh sách cảm biến
app.MapGet("/sensors", async (SensorDbContext db) =>
    await db.Sensors
        .AsNoTracking()
        .Select(s => new { s.Id, s.Name, s.Type, s.Threshold })
        .ToListAsync());

// TODO (bước sau): POST /sensors/{id}/readings, GET /sensors/{id}/readings/latest, GET /sensors/{id}/readings

app.Run();