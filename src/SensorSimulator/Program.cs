using System.Globalization;
using System.Net.Http.Json;
using Shared.Contracts;

// Cấu hình lấy từ biến môi trường (dùng được cả khi chạy trong Docker)
var baseUrl = Env("SensorApi__BaseUrl", "http://localhost:5000");
var sensorCount = Math.Max(1, int.Parse(Env("Simulator__SensorCount", "3"), CultureInfo.InvariantCulture));
var intervalSeconds = double.Parse(Env("Simulator__IntervalSeconds", "2"), CultureInfo.InvariantCulture);
var alertChance = double.Parse(Env("Simulator__AlertChance", "0.15"), CultureInfo.InvariantCulture);

var profiles = new[]
{
    new SensorProfile("Nhiet do", "temperature", 35, 24, 33, 36, 45),
    new SensorProfile("Do am", "humidity", 80, 45, 75, 82, 95),
    new SensorProfile("Nong do CO2", "co2", 1000, 400, 900, 1050, 1500),
};

var consoleLock = new object();
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
var ct = cts.Token;

using var http = new HttpClient { BaseAddress = new Uri(baseUrl), Timeout = TimeSpan.FromSeconds(10) };

void Log(ConsoleColor color, string text)
{
    lock (consoleLock)
    {
        Console.ForegroundColor = color;
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {text}");
        Console.ResetColor();
    }
}

async Task WaitForApiAsync()
{
    while (true)
    {
        try
        {
            var res = await http.GetAsync("/health", ct);
            if (res.IsSuccessStatusCode) return;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log(ConsoleColor.Yellow, $"Sensor API chua san sang ({ex.Message}), thu lai sau 3 giay");
        }
        await Task.Delay(TimeSpan.FromSeconds(3), ct);
    }
}

// Dùng lại cảm biến đã có (khớp theo tên), chưa có thì đăng ký mới
async Task<List<SimSensor>> EnsureSensorsAsync()
{
    while (true)
    {
        try
        {
            var existing = await http.GetFromJsonAsync<List<SensorInfo>>("/sensors", ct) ?? new List<SensorInfo>();
            var result = new List<SimSensor>();

            for (var i = 0; i < sensorCount; i++)
            {
                var profile = profiles[i % profiles.Length];
                var name = $"{profile.Name} {i + 1}";

                var found = existing.FirstOrDefault(x => x.Name == name);
                if (found is null)
                {
                    var res = await http.PostAsJsonAsync("/sensors",
                        new CreateSensorRequest(name, profile.Type, profile.Threshold), ct);
                    res.EnsureSuccessStatusCode();
                    found = await res.Content.ReadFromJsonAsync<SensorInfo>(ct);
                    Log(ConsoleColor.Green, $"Da dang ky cam bien {name} (nguong {profile.Threshold})");
                }
                else
                {
                    Log(ConsoleColor.Green, $"Dung lai cam bien {name}");
                }

                result.Add(new SimSensor(found!.Id, name, profile));
            }
            return result;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log(ConsoleColor.Yellow, $"Chua dang ky duoc cam bien ({ex.Message}), thu lai sau 3 giay");
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }
}

async Task RunSensorAsync(SimSensor sensor)
{
    // Lệch pha ban đầu để các cảm biến không gửi cùng một lúc
    await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000)), ct);

    var p = sensor.Profile;
    while (!ct.IsCancellationRequested)
    {
        var isSpike = Random.Shared.NextDouble() < alertChance;
        var value = isSpike ? Between(p.AlertMin, p.AlertMax) : Between(p.NormalMin, p.NormalMax);
        value = Math.Round(value, 1);

        try
        {
            var res = await http.PostAsJsonAsync($"/sensors/{sensor.Id}/readings",
                new SensorReadingRequest(DateTimeOffset.UtcNow, value), ct);

            if (res.IsSuccessStatusCode)
                Log(isSpike ? ConsoleColor.Magenta : ConsoleColor.Gray,
                    $"{sensor.Name}: {value}{(isSpike ? "  <-- vuot nguong" : "")}");
            else
                Log(ConsoleColor.Red, $"{sensor.Name}: API tra ve loi {(int)res.StatusCode}");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // API tạm ngừng: ghi log và thử lại ở lần sau, không dừng chương trình
            Log(ConsoleColor.Yellow, $"{sensor.Name}: khong gui duoc ({ex.Message}), se thu lai");
        }

        await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), ct);
    }
}

Log(ConsoleColor.Cyan, $"Simulator: {sensorCount} cam bien, moi {intervalSeconds}s, API {baseUrl}. Nhan Ctrl+C de dung.");

try
{
    await WaitForApiAsync();
    var sensors = await EnsureSensorsAsync();
    await Task.WhenAll(sensors.Select(RunSensorAsync));
}
catch (OperationCanceledException)
{
    // Người dùng nhấn Ctrl+C
}

Log(ConsoleColor.Cyan, "Da dung simulator");

static string Env(string name, string fallback) =>
    Environment.GetEnvironmentVariable(name) ?? fallback;

static double Between(double min, double max) =>
    min + Random.Shared.NextDouble() * (max - min);

record SensorProfile(
    string Name, string Type, double Threshold,
    double NormalMin, double NormalMax, double AlertMin, double AlertMax);

record SensorInfo(Guid Id, string Name);

record SimSensor(Guid Id, string Name, SensorProfile Profile);