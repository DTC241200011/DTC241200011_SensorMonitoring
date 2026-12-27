using Microsoft.EntityFrameworkCore;
using Shared.Contracts;
using Shared.Data;
using SensorApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<SensorDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<RabbitMqPublisher>();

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

// 3. Nhận dữ liệu đo: kiểm tra cảm biến rồi đưa vào RabbitMQ (không ghi DB tại đây)
app.MapPost("/sensors/{id:guid}/readings", async (
    Guid id,
    SensorReadingRequest req,
    SensorDbContext db,
    RabbitMqPublisher publisher,
    ILogger<Program> logger) =>
{
    var exists = await db.Sensors.AnyAsync(s => s.Id == id);
    if (!exists)
        return Results.NotFound(new { error = "Sensor không tồn tại" });

    var message = new ReadingReceived(
        Guid.NewGuid(),
        id,
        (req.Timestamp ?? DateTimeOffset.UtcNow).ToUniversalTime(),
        req.Value);

    try
    {
        await publisher.PublishReadingAsync(message);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Cannot publish reading {ReadingId} of sensor {SensorId}", message.ReadingId, id);
        return Results.Problem("Không gửi được dữ liệu vào hàng đợi", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    logger.LogInformation("Queued reading {ReadingId} of sensor {SensorId}: {Value}",
        message.ReadingId, id, message.Value);

    return Results.Accepted(value: new { message.ReadingId, message.SensorId, message.Timestamp, message.Value });
});

// 4. Dữ liệu đo mới nhất của một cảm biến
app.MapGet("/sensors/{id:guid}/readings/latest", async (Guid id, SensorDbContext db) =>
{
    if (!await db.Sensors.AnyAsync(s => s.Id == id))
        return Results.NotFound(new { error = "Sensor không tồn tại" });

    var latest = await db.Readings
        .AsNoTracking()
        .Where(r => r.SensorId == id)
        .OrderByDescending(r => r.Timestamp)
        .Select(r => new { r.Id, r.SensorId, r.Timestamp, r.Value, r.IsAlert })
        .FirstOrDefaultAsync();

    return latest is null
        ? Results.NotFound(new { error = "Cảm biến chưa có dữ liệu đo" })
        : Results.Ok(latest);
});

// 5. Lịch sử dữ liệu đo theo khoảng thời gian: ?from=...&to=...&limit=...
app.MapGet("/sensors/{id:guid}/readings", async (
    Guid id,
    DateTimeOffset? @from,
    DateTimeOffset? to,
    int? limit,
    SensorDbContext db) =>
{
    if (!await db.Sensors.AnyAsync(s => s.Id == id))
        return Results.NotFound(new { error = "Sensor không tồn tại" });

    if (@from is not null && to is not null && @from > to)
        return Results.BadRequest(new { error = "from phải nhỏ hơn hoặc bằng to" });

    var take = Math.Clamp(limit ?? 100, 1, 1000);

    var query = db.Readings.AsNoTracking().Where(r => r.SensorId == id);

    if (@from is not null)
    {
        var fromUtc = @from.Value.ToUniversalTime();
        query = query.Where(r => r.Timestamp >= fromUtc);
    }
    if (to is not null)
    {
        var toUtc = to.Value.ToUniversalTime();
        query = query.Where(r => r.Timestamp <= toUtc);
    }

    var items = await query
        .OrderByDescending(r => r.Timestamp)
        .Take(take)
        .Select(r => new { r.Id, r.Timestamp, r.Value, r.IsAlert })
        .ToListAsync();

    return Results.Ok(items);
});

app.Run();